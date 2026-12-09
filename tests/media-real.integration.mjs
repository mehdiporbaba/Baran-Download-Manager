import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdir, readFile, writeFile, copyFile, readdir } from 'node:fs/promises'
import { resolve, join, basename } from 'node:path'

assert.equal(process.platform, 'win32', 'Real native media acceptance requires Windows; this gate must not silently skip')
const root = resolve('.tools/media-real-integration', `${Date.now()}-${process.pid}`)
const profile = join(root, 'profile'), output = join(root, 'output'), sources = join(root, 'sources')
await Promise.all([mkdir(profile, { recursive: true }), mkdir(output, { recursive: true }), mkdir(sources, { recursive: true })])
const app = resolve('dist/native/Baran Download Manager.exe'), fixture = join(root, 'RealMediaFixture.exe')
await copyFile(app, join(root, 'Baran Download Manager.exe'))

// The adapter replaces only extraction input with a synthetic info JSON. All
// download flags, process events, merging and publication run through the
// production Media class and actual upstream yt-dlp/FFmpeg executables.
const source = String.raw`
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Baran;
class RealMediaFixture {
  static int Main(string[] args){try{return Run(args).GetAwaiter().GetResult();}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
  static async Task<int> Run(string[] args){
    if(args.Length>0&&(args[0]=="--paths"||args[0]=="--download")){
      var store=new StateStore(args[1]);store.Settings["proxyMode"]="direct";store.Settings["cookiesFile"]="";store.Settings["cookiesBrowser"]="";
      using(var network=new NativeNetwork(store)){
        var media=new Media(store,network,AppDomain.CurrentDomain.BaseDirectory);
        if(args[0]=="--paths"){
          foreach(string name in new[]{"yt-dlp","ffmpeg"})if(media.Binary(name).Length==0)await media.InstallManaged(name);
          string ytdlp=media.Binary("yt-dlp"),ffmpeg=media.Binary("ffmpeg"),ffprobe=media.Binary("ffprobe");
          if(!File.Exists(ytdlp)||!File.Exists(ffmpeg)||!File.Exists(ffprobe))throw new Exception("Actual yt-dlp, FFmpeg and ffprobe are required");
          Console.WriteLine(J.Encode(J.Obj("ytdlp",ytdlp,"ffmpeg",ffmpeg,"ffprobe",ffprobe)));return 0;
        }
        store.Settings["ytDlpPath"]=System.Reflection.Assembly.GetExecutingAssembly().Location;
        store.Settings["ffmpegPath"]=Environment.GetEnvironmentVariable("BARAN_REAL_FFMPEG");
        string url=args[3];var probe=await media.Probe(url);
        if(J.List(J.Get(probe,"chapters")).Length!=2)throw new Exception("Actual helper chapter probe failed: "+J.Encode(J.Obj("title",J.Str(probe,"title"),"chapters",J.Get(probe,"chapters"),"isPlaylist",J.Bool(probe,"isPlaylist"),"formats",J.List(J.Get(probe,"formats")).Length)));
        var task=new DownloadRecord(J.Obj("id",Guid.NewGuid().ToString("N"),"dir",args[2],"fileName","fixture.mp4","url",url,"youtube",J.Obj("selector","fixture-video+fixture-audio","subtitles",true,"subtitleLanguages","fa,en","embedChapters",true)));
        bool postprocess=false;
        await media.Download(task,CancellationToken.None,(item,patch)=>{lock(item.Data){foreach(var pair in patch)item.Data[pair.Key]=pair.Value;if(J.Str(patch,"status")=="verifying")postprocess=true;}});
        if(J.Str(task.Data,"status")!="completed"||!postprocess)throw new Exception("Real helper completion must follow postprocessing");
        Console.WriteLine(J.Encode(task.Data));return 0;
      }
    }
    string executable=Environment.GetEnvironmentVariable("BARAN_REAL_YTDLP"),info=Environment.GetEnvironmentVariable("BARAN_REAL_INFO");
    if(!File.Exists(executable)||!File.Exists(info))throw new Exception("Missing real helper fixture paths");
    var command=new List<string>();foreach(string arg in args){if(arg=="--")break;command.Add(arg);}command.Add("--load-info-json");command.Add(info);
    // A Windows CREATE_NO_WINDOW child does not reliably inherit a redirected
    // parent's standard handles. Forward both pipes explicitly so production
    // Media.Run receives the real helper's JSON and progress events.
    Console.OutputEncoding=new UTF8Encoding(false);
    using(var child=new Process{StartInfo=new ProcessStartInfo(executable,String.Join(" ",command.Select(J.Quote))){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8}}){
      child.OutputDataReceived+=(sender,eventArgs)=>{if(eventArgs.Data!=null)Console.WriteLine(eventArgs.Data);};
      child.ErrorDataReceived+=(sender,eventArgs)=>{if(eventArgs.Data!=null)Console.Error.WriteLine(eventArgs.Data);};
      child.Start();child.BeginOutputReadLine();child.BeginErrorReadLine();child.WaitForExit();return child.ExitCode;
    }
  }
}`
await writeFile(join(root, 'RealMediaFixture.cs'), source)
const compiler = `${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`
const compiled = spawnSync(compiler, ['/nologo', '/r:System.Core.dll', `/r:${app}`, `/out:${fixture}`, join(root, 'RealMediaFixture.cs')], { encoding: 'utf8' })
assert.equal(compiled.status, 0, compiled.stdout + compiled.stderr)

async function run(executable, args, { timeout = 120000, env = process.env } = {}) {
  return await new Promise((resolveResult, reject) => {
    const child = spawn(executable, args, { env, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] })
    let stdout = '', stderr = '', settled = false
    const timer = setTimeout(() => {
      spawnSync('taskkill.exe', ['/pid', String(child.pid), '/T', '/F'], { windowsHide: true })
      finish(new Error(`${basename(executable)} timed out: ${stderr.slice(-6000)}`))
    }, timeout)
    function finish(error) { if (settled) return; settled = true; clearTimeout(timer); error ? reject(error) : resolveResult(stdout) }
    child.stdout.on('data', data => { stdout += data.toString(); if (stdout.length > 1024 * 1024) child.kill() })
    child.stderr.on('data', data => { stderr = (stderr + data.toString()).slice(-65536) })
    child.on('error', finish)
    child.on('close', code => finish(code === 0 ? undefined : new Error(`${basename(executable)} exited ${code}: ${stderr}`)))
  })
}

// Missing tools are installed once into this isolated profile by the same
// bounded upstream asset/digest/Authenticode/generation flow users receive.
const tools = JSON.parse(await run(fixture, ['--paths', profile], { timeout: 15 * 60 * 1000 }))
for (const name of ['ytdlp', 'ffmpeg', 'ffprobe']) assert.ok(tools[name], `${name} path`)
console.log(`Real helper acceptance: ${tools.ytdlp}; ${tools.ffmpeg}`)
await run(tools.ffmpeg, ['-hide_banner', '-loglevel', 'error', '-f', 'lavfi', '-i', 'color=c=blue:s=320x180:r=15', '-t', '2', '-an', '-c:v', 'mpeg4', '-q:v', '5', '-y', join(sources, 'video.mp4')])
await run(tools.ffmpeg, ['-hide_banner', '-loglevel', 'error', '-f', 'lavfi', '-i', 'sine=frequency=440:sample_rate=44100', '-t', '2', '-vn', '-c:a', 'aac', '-y', join(sources, 'audio.m4a')])
const captions = { en: 'Baran synthetic subtitle', fa: 'زیرنویس آزمایشی باران' }
for (const [language, caption] of Object.entries(captions)) await writeFile(join(sources, `${language}.vtt`), `WEBVTT\n\n00:00:00.000 --> 00:00:01.500\n${caption}\n`)
const payloads = new Map(await Promise.all(['video.mp4', 'audio.m4a', 'en.vtt', 'fa.vtt'].map(async name => [`/${name}`, await readFile(join(sources, name))])))
const requests = new Set(), unexpected = []
const server = createServer((request, response) => {
  const data = payloads.get(request.url)
  if (!data || !['HEAD', 'GET'].includes(request.method)) { unexpected.push(`${request.method} ${request.url}`); response.writeHead(404).end(); return }
  if (request.headers.authorization || request.headers.cookie) unexpected.push('Unexpected request credentials')
  requests.add(request.url)
  response.writeHead(200, { 'Content-Length': data.length, 'Content-Type': request.url.endsWith('.vtt') ? 'text/vtt; charset=utf-8' : 'application/octet-stream' })
  response.end(request.method === 'HEAD' ? undefined : data)
})
await new Promise(resolveListen => server.listen(0, '127.0.0.1', resolveListen))
try {
  const origin = `http://127.0.0.1:${server.address().port}`, infoPath = join(root, 'info.json')
  const info = {
    id: 'baran-synthetic', title: 'Baran synthetic media', duration: 2, extractor: 'generic', extractor_key: 'Generic', webpage_url: `${origin}/fixture`,
    formats: [
      { format_id: 'fixture-video', url: `${origin}/video.mp4`, ext: 'mp4', vcodec: 'mp4v', acodec: 'none', width: 320, height: 180, fps: 15 },
      { format_id: 'fixture-audio', url: `${origin}/audio.m4a`, ext: 'm4a', vcodec: 'none', acodec: 'mp4a.40.2', asr: 44100 },
    ],
    subtitles: Object.fromEntries(Object.keys(captions).map(language => [language, [{ ext: 'vtt', url: `${origin}/${language}.vtt` }]])),
    chapters: [{ start_time: 0, end_time: 1, title: 'First synthetic chapter' }, { start_time: 1, end_time: 2, title: 'Second synthetic chapter' }],
  }
  await writeFile(infoPath, JSON.stringify(info))
  await writeFile(join(output, 'fixture.mp4'), 'existing user file')
  const result = JSON.parse(await run(fixture, ['--download', profile, output, `${origin}/fixture`], { env: { ...process.env, BARAN_REAL_YTDLP: tools.ytdlp, BARAN_REAL_FFMPEG: tools.ffmpeg, BARAN_REAL_INFO: infoPath } }))
  assert.equal(result.status, 'completed')
  assert.equal(basename(result.filePath), 'fixture (1).mp4')
  assert.equal(await readFile(join(output, 'fixture.mp4'), 'utf8'), 'existing user file')
  for (const [language, caption] of Object.entries(captions)) assert.ok((await readFile(join(output, `fixture (1).${language}.vtt`), 'utf8')).includes(caption))
  const media = JSON.parse(await run(tools.ffprobe, ['-v', 'error', '-show_streams', '-show_chapters', '-of', 'json', result.filePath]))
  assert.ok(media.streams.some(stream => stream.codec_type === 'video'), 'Merged video stream')
  assert.ok(media.streams.some(stream => stream.codec_type === 'audio'), 'Merged audio stream')
  assert.deepEqual(media.chapters.map(chapter => chapter.tags.title), info.chapters.map(chapter => chapter.title), 'Embedded chapter titles')
  assert.equal(media.chapters.length, 2)
  assert.ok(media.chapters.every(chapter => Number(chapter.end_time) > Number(chapter.start_time)))
  assert.equal((await readdir(output)).some(name => name.startsWith('.baran-media-')), false, 'Owned staging cleanup')
  assert.deepEqual([...requests].sort(), [...payloads.keys()].sort(), 'Media and both subtitles fetched from loopback only')
  assert.deepEqual(unexpected, [])
  console.log('PASS real media: actual yt-dlp + FFmpeg audio/video merge, literal fa/en subtitle files, native chapter probe/embedding, postprocessing lifecycle and collision-safe publication')
} finally {
  server.closeAllConnections()
  await new Promise(resolveClose => server.close(resolveClose))
}
