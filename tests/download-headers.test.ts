import assert from 'node:assert/strict'
import { test } from 'node:test'
import { downloadHeaders } from '../src/renderer/src/lib/downloadHeaders'

test('HTTP request fields retain the entered browser context and exclude FTP credentials', () => {
  assert.deepEqual(downloadHeaders('https://cdn.example/archive.rar', {
    referer: ' https://site.example/download/ ',
    ua: ' Firefox fixture ',
    cookie: ' session=fixture; other=value ',
    ftpUser: 'private-user',
    ftpPassword: 'private-password'
  }), {
    Referer: 'https://site.example/download/',
    'User-Agent': 'Firefox fixture',
    Cookie: 'session=fixture; other=value'
  })
  assert.equal(downloadHeaders('http://cdn.example/archive.rar', { referer: ' ', ua: '\t', cookie: '' }), undefined)
})

test('FTP requests retain exact credential strings without HTTP headers', () => {
  for (const protocol of ['ftp', 'ftps']) {
    assert.deepEqual(downloadHeaders(`${protocol}://example.com/archive.rar`, {
      ftpUser: ' user ', ftpPassword: ' password ',
      referer: 'https://site.example/', ua: 'fixture', cookie: 'session=fixture'
    }), { ftpUser: ' user ', ftpPassword: ' password ' })
    assert.deepEqual(downloadHeaders(`${protocol}://example.com/archive.rar`, {}), { ftpUser: '', ftpPassword: '' })
  }
})

test('a newly opened form uses an empty snapshot without retaining earlier HTTP credentials', () => {
  const previous = downloadHeaders('https://first.example/private', { cookie: 'session=fixture' })
  assert.deepEqual(previous, { Cookie: 'session=fixture' })
  assert.equal(downloadHeaders('https://second.example/public.rar', {}), undefined)
  assert.deepEqual(previous, { Cookie: 'session=fixture' })
})
