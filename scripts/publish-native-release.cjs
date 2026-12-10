const fs = require('node:fs')
const path = require('node:path')
const { createHash } = require('node:crypto')

const sha256 = bytes => createHash('sha256').update(bytes).digest('hex')

async function publishNativeRelease({ github, context, core, loadReleaseNotes }) {
  const repo = context.repo
  const version = JSON.parse(fs.readFileSync('package.json', 'utf8')).version
  const tag = `v${version}`
  if (version !== '2.2.1' || context.eventName !== 'push' || context.ref !== 'refs/heads/main' || !String(context.payload.head_commit?.message).startsWith(`Release ${tag}`)) {
    throw new Error('Public publication requires the explicit merged-main release request')
  }
  const currentMain = (await github.rest.git.getRef({ ...repo, ref: 'heads/main' })).data.object.sha
  if (currentMain !== context.sha) throw new Error('Main moved after this release build; review the new head before publishing')

  for (const workflow of ['validate.yml', 'gitleaks.yml']) {
    let passed = false
    for (let attempt = 0; attempt < 18; attempt++) {
      const { data } = await github.rest.actions.listWorkflowRuns({ ...repo, workflow_id: workflow, head_sha: context.sha, event: 'push', per_page: 100 })
      const run = data.workflow_runs.find(item => item.head_sha === context.sha && item.event === 'push')
      if (run?.status === 'completed') {
        if (run.conclusion !== 'success') throw new Error(`${workflow} did not pass for the release commit`)
        passed = true
        break
      }
      await new Promise(resolve => setTimeout(resolve, 10000))
    }
    if (!passed) throw new Error(`No successful ${workflow} result for the release commit`)
  }

  const body = loadReleaseNotes(tag)
  const firefoxVersion = JSON.parse(fs.readFileSync('browser-extension/manifest.firefox.json', 'utf8')).version
  const signed = JSON.parse(fs.readFileSync('browser-extension/signed/release.json', 'utf8'))
  const firefoxName = `Baran-Firefox-Extension-${firefoxVersion}-signed.xpi`
  if (firefoxVersion !== '1.0.5' || signed.version !== firefoxVersion || signed.file !== firefoxName || signed.status !== 'signed-package-verified') {
    throw new Error('The public Firefox source needs its corresponding genuinely signed package')
  }
  const installSource = fs.readFileSync('native/BrowserInstallation.cs', 'utf8')
  if (!installSource.includes(firefoxName) || !installSource.includes(signed.sha256)) throw new Error('Native Firefox pins differ from verified signing metadata')
  const sumsName = `SHA256SUMS-Native-${version}.txt`
  const expected = [
    `Baran-Download-Manager-Native-Setup-${version}-x64.exe`,
    `Baran-Download-Manager-Native-Portable-${version}-x64.zip`,
    `Baran-Browser-Extension-${firefoxVersion}.zip`,
    firefoxName,
    `Baran-Chrome-Store-Submission-${firefoxVersion}.zip`
  ]
  const updateManifest = `Baran-Update-Manifest-${tag}.p7s`
  if (fs.existsSync(path.join('artifacts', updateManifest))) expected.push(updateManifest)
  const checksums = new Map()
  for (const line of fs.readFileSync(path.join('artifacts', sumsName), 'utf8').trim().split(/\r?\n/)) {
    const match = /^([a-f0-9]{64})  ([A-Za-z0-9._-]+)$/.exec(line)
    if (!match || checksums.has(match[2])) throw new Error('Invalid or duplicate release checksum record')
    checksums.set(match[2], match[1])
  }
  if (checksums.size !== expected.length || expected.some(name => !checksums.has(name))) throw new Error('Release checksum inventory is incomplete')
  const names = [...expected, sumsName].sort()
  const actual = fs.readdirSync('artifacts').sort()
  if (JSON.stringify(actual) !== JSON.stringify(names)) throw new Error('Unexpected or missing release artifact')
  const assets = names.map(name => {
    const bytes = fs.readFileSync(path.join('artifacts', name)), digest = sha256(bytes)
    if (!bytes.length || (checksums.has(name) && checksums.get(name) !== digest)) throw new Error(`Release bytes failed verification: ${name}`)
    if (/Native-(?:Setup|Portable)/.test(name) && bytes.length > 30 * 1024 * 1024) throw new Error('Native release package exceeds the reviewed size bound')
    if (name === firefoxName && digest !== signed.sha256) throw new Error('Firefox artifact differs from the verified Mozilla package')
    return { name, bytes, digest }
  })

  const releases = await github.paginate(github.rest.repos.listReleases, { ...repo, per_page: 100 })
  let release = releases.find(item => item.tag_name === tag)
  if (release && !release.draft) throw new Error(`${tag} is already published; published assets are immutable`)
  if (release && release.target_commitish !== context.sha) throw new Error('Existing release draft belongs to another source commit')
  async function verifyTag(allowMissing) {
    let target
    try { target = (await github.rest.git.getRef({ ...repo, ref: `tags/${tag}` })).data.object }
    catch (error) { if (allowMissing && error.status === 404) return; throw error }
    for (let depth = 0; target.type === 'tag' && depth < 8; depth++) {
      target = (await github.rest.git.getTag({ ...repo, tag_sha: target.sha })).data.object
    }
    if (target.type !== 'commit' || target.sha !== context.sha) throw new Error('Release tag points at another source commit')
  }
  await verifyTag(true)
  if (!release) {
    release = (await github.rest.repos.createRelease({ ...repo, tag_name: tag, target_commitish: context.sha, name: `Baran Download Manager ${version} — Native Windows`, body, draft: true, prerelease: false })).data
  }
  async function verifyDraft() {
    const current = (await github.rest.repos.getRelease({ ...repo, release_id: release.id })).data
    if (!current.draft || current.tag_name !== tag || current.target_commitish !== context.sha) throw new Error('Release draft identity changed; no published assets may be modified')
  }
  const previous = await github.paginate(github.rest.repos.listReleaseAssets, { ...repo, release_id: release.id, per_page: 100 })
  for (const asset of assets) {
    await verifyDraft()
    const old = previous.find(item => item.name === asset.name)
    if (old) {
      if (old.state !== 'uploaded' || old.size !== asset.bytes.length || old.digest !== `sha256:${asset.digest}`) throw new Error(`Existing draft asset conflicts with the reviewed bytes: ${asset.name}`)
      continue
    }
    const uploaded = (await github.rest.repos.uploadReleaseAsset({ ...repo, release_id: release.id, name: asset.name, data: asset.bytes })).data
    if (uploaded.state !== 'uploaded' || uploaded.size !== asset.bytes.length || uploaded.digest !== `sha256:${asset.digest}`) throw new Error(`Uploaded asset failed verification: ${asset.name}`)
  }
  const uploaded = await github.paginate(github.rest.repos.listReleaseAssets, { ...repo, release_id: release.id, per_page: 100 })
  if (uploaded.length !== assets.length || assets.some(asset => !uploaded.some(item => item.name === asset.name && item.state === 'uploaded' && item.size === asset.bytes.length && item.digest === `sha256:${asset.digest}`))) {
    throw new Error('Complete uploaded release inventory did not match the reviewed local bytes')
  }
  if ((await github.rest.git.getRef({ ...repo, ref: 'heads/main' })).data.object.sha !== context.sha) throw new Error('Main moved during artifact upload')
  await verifyTag(true)
  await verifyDraft()
  const published = (await github.rest.repos.updateRelease({ ...repo, release_id: release.id, body, draft: false, prerelease: false, make_latest: 'true', target_commitish: context.sha })).data
  if (published.draft || published.prerelease || published.tag_name !== tag) throw new Error('Release publication did not reach the requested stable state')
  await verifyTag(false)
  core.notice(`Published ${published.html_url}`)
}

module.exports = { publishNativeRelease }
