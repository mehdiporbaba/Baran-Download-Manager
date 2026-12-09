using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // A bounded classic-ZIP reader. No external extraction executable, no
  // extraction of links, no archive-controlled absolute paths.
  public sealed class ZipWorkbench {
    const int MiB=1024*1024,MaxEntries=2000,MaxCompressed=32*MiB,MaxOutput=256*MiB;
    readonly NativeNetwork network;
    readonly StateStore store;
    readonly object gate=new object();
    CancellationTokenSource active;
    Task<object> work;
    public ZipWorkbench(NativeNetwork n,StateStore s){network=n;store=s;}
    public void Cancel(){lock(gate){if(active!=null)active.Cancel();}}
    public async Task Stop(){
      Task<object> running;
      lock(gate){if(active!=null)active.Cancel();running=work;}
      if(running!=null)try{await running.ConfigureAwait(false);}catch(Exception){}
    }
    public Task<object> Run(object input,object local,bool extract){
      lock(gate){
        if(active!=null)throw new InvalidOperationException("Another ZIP operation is running");
        var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(5));active=cancel;
        work=Task.Run(async()=>{
          try{
            using(var source=await Open(input,local,cancel.Token).ConfigureAwait(false)){
              var directory=await DirectoryOf(source,cancel.Token).ConfigureAwait(false);
              if(!extract)return J.Obj("fingerprint",directory.Fingerprint,"size",source.Length,"remote",source is Remote,"entries",directory.Entries.Select(e=>e.Export()).ToArray());
              if(J.Str(input,"fingerprint")!=directory.Fingerprint)throw new InvalidDataException("Archive changed since preview; inspect it again");
              return await Extract(source,directory,input,cancel.Token).ConfigureAwait(false);
            }
          }finally{lock(gate){active=null;cancel.Dispose();}}
        });
        return work;
      }
    }
    public Task<object> Repair(object input,object local){
      lock(gate){
        if(active!=null)throw new InvalidOperationException("Another ZIP operation is running");
        var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(10));active=cancel;
        work=Task.Run(async()=>{
          try{return await RepairCore(input,local,cancel.Token).ConfigureAwait(false);}
          finally{lock(gate){active=null;cancel.Dispose();}}
        });return work;
      }
    }
    abstract class Source:IDisposable {
      public long Length;public string Identity;
      public abstract Task<byte[]> Read(long offset,int count,CancellationToken token);
      protected void Check(long offset,int count){if(offset<0||count<0||offset>Length||count>Length-offset||count>MaxCompressed)throw new InvalidDataException("ZIP read is outside its bounded range");}
      public virtual void Dispose(){}
    }
    sealed class Local:Source{
      readonly FileStream stream;
      public Local(string path){
        if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Archive is missing or is a reparse point");
        stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        Length=stream.Length;Identity="local:"+Path.GetFullPath(path)+":"+File.GetLastWriteTimeUtc(path).Ticks;
      }
      public override async Task<byte[]> Read(long offset,int count,CancellationToken token){
        Check(offset,count);stream.Position=offset;var bytes=new byte[count];int pos=0;
        while(pos<count){int n=await stream.ReadAsync(bytes,pos,count-pos,token).ConfigureAwait(false);if(n==0)throw new EndOfStreamException("Short ZIP read");pos+=n;}
        return bytes;
      }
      public override void Dispose(){stream.Dispose();}
    }
    sealed class Remote:Source{
      readonly NativeNetwork net;readonly string url,etag;
      public Remote(NativeNetwork net,string url,string etag,long size){this.net=net;this.url=url;this.etag=etag;Length=size;Identity="remote:"+url+":"+etag;}
      public override async Task<byte[]> Read(long offset,int count,CancellationToken token){
        Check(offset,count);if(count==0)return new byte[0];
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
          limit.CancelAfter(TimeSpan.FromSeconds(60));
          var headers=new Dictionary<string,string>{{"If-Range",etag}};
          using(await net.Budget.Enter(url,limit.Token).ConfigureAwait(false))
          using(var response=await net.Open(url,headers,limit.Token,offset,offset+count-1,false).ConfigureAwait(false))
          using(limit.Token.Register(response.Close)){
            string range="bytes "+offset+"-"+(offset+count-1)+"/"+Length;
            if((int)response.StatusCode!=206||response.Headers["ETag"]!=etag||response.Headers["Content-Range"]!=range||response.ContentLength!=count)throw new InvalidDataException("ZIP server changed its validator or returned an invalid range");
            string encoding=response.Headers["Content-Encoding"]??"";
            if(encoding.Length>0&&!encoding.Equals("identity",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Encoded ZIP range refused");
            using(var stream=response.GetResponseStream()){
              byte[] bytes=new byte[count];int pos=0;
              while(pos<count){
                int n;
                using(var allowance=await net.Usage.Reserve(Math.Min(65536,count-pos),limit.Token).ConfigureAwait(false)){
                  n=await stream.ReadAsync(bytes,pos,allowance.Length,limit.Token).ConfigureAwait(false);allowance.Commit(n);
                }
                if(n==0)throw new EndOfStreamException("Short ZIP range");pos+=n;
              }
              return bytes;
            }
          }
        }
      }
    }
    async Task<Source> Open(object input,object local,CancellationToken token){
      string url=J.Str(input,"url"),id=J.Str(input,"taskId");
      if(url.Length>0&&id.Length>0)throw new ArgumentException("Choose a local or remote ZIP, not both");
      if(id.Length>0){
        string path=J.Str(local,"filePath");
        if(J.Str(local,"id")!=id||J.Str(local,"status")!="completed"||!Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Select a completed ZIP download");
        return new Local(path);
      }
      var probe=await network.Probe(J.Url(url).AbsoluteUri,null,token).ConfigureAwait(false);
      string tag=J.Str(probe,"etag");long size=J.Num(probe,"size");
      if(!J.Bool(probe,"resumable")||size<22||!Regex.IsMatch(tag??"","^\"[^\"\\r\\n]*\"$"))throw new InvalidDataException("Remote ZIP needs a known size, HTTP Range and a strong ETag");
      return new Remote(network,J.Str(probe,"finalUrl"),tag,size);
    }
    static ushort U16(byte[] b,int at){return (ushort)(b[at]|(b[at+1]<<8));}
    static uint U32(byte[] b,int at){return (uint)b[at]|((uint)b[at+1]<<8)|((uint)b[at+2]<<16)|((uint)b[at+3]<<24);}
    static string SafeName(string name){
      if(String.IsNullOrEmpty(name)||name.Length>230||name.IndexOf('\\')>=0||name.StartsWith("/")||name.EndsWith("/"))return null;
      var parts=name.Split('/');
      foreach(string part in parts){
        if(part.Length==0||part.Length>120||part=="."||part==".."||part.EndsWith(".")||part.EndsWith(" ")||part.Any(c=>c<32||"<>:\"|?*".IndexOf(c)>=0))return null;
        if(Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])($|\.)",RegexOptions.IgnoreCase))return null;
      }
      return String.Join(Path.DirectorySeparatorChar.ToString(),parts);
    }
    sealed class Entry {
      public int Id,Flags,Method;public long Offset,Compressed,Size;public uint Crc;public byte[] RawName;
      public string Name,Relative,Reason="";
      public object Export(){return J.Obj("id",Id,"name",Name,"size",Size,"compressed",Compressed,"selectable",Reason.Length==0,"reason",Reason);}
    }
    sealed class Index {public long Central,CentralLength;public string Fingerprint,DirectoryHash;public Entry[] Entries;}
    static async Task<Index> DirectoryOf(Source source,CancellationToken token){
      if(source.Length<22)throw new InvalidDataException("ZIP end record is missing");
      int tailSize=(int)Math.Min(source.Length,65557);long tailStart=source.Length-tailSize;
      byte[] tail=await source.Read(tailStart,tailSize,token).ConfigureAwait(false);int end=-1;
      for(int p=tail.Length-22;p>=0;p--)if(U32(tail,p)==0x06054b50u&&p+22+U16(tail,p+20)==tail.Length){end=p;break;}
      if(end<0)throw new InvalidDataException("ZIP end record is missing");
      int count=U16(tail,end+10);long length=U32(tail,end+12),offset=U32(tail,end+16);
      if(U16(tail,end+4)!=0||U16(tail,end+6)!=0||U16(tail,end+8)!=count||count==65535||length==UInt32.MaxValue||offset==UInt32.MaxValue)throw new InvalidDataException("Multi-disk and ZIP64 archives are not supported by this preview");
      if(count>MaxEntries||length>8*MiB||offset+length!=tailStart+end)throw new InvalidDataException("ZIP directory exceeds its limit or has unsupported layout");
      byte[] central=await source.Read(offset,(int)length,token).ConfigureAwait(false);int cursor=0;
      var entries=new List<Entry>();
      for(int i=0;i<count;i++){
        token.ThrowIfCancellationRequested();
        if(cursor>central.Length-46||U32(central,cursor)!=0x02014b50u)throw new InvalidDataException("Invalid ZIP directory entry");
        int nameLen=U16(central,cursor+28),extra=U16(central,cursor+30),comment=U16(central,cursor+32);
        if(nameLen<1||nameLen>4096||cursor+46+nameLen+extra+comment>central.Length)throw new InvalidDataException("Invalid ZIP name or extra field");
        var raw=new byte[nameLen];Buffer.BlockCopy(central,cursor+46,raw,0,nameLen);
        int flags=U16(central,cursor+8),method=U16(central,cursor+10);
        var encoding=(flags&2048)!=0?(Encoding)new UTF8Encoding(false,true):Encoding.GetEncoding(437);
        string name=encoding.GetString(raw);
        uint attrs=U32(central,cursor+38),mode=(attrs>>16)&0xf000u;
        var entry=new Entry{Id=i,Name=name,Relative=SafeName(name),RawName=raw,Flags=flags,Method=method,Crc=U32(central,cursor+16),Compressed=U32(central,cursor+20),Size=U32(central,cursor+24),Offset=U32(central,cursor+42)};
        if(U16(central,cursor+34)!=0||entry.Compressed==UInt32.MaxValue||entry.Size==UInt32.MaxValue||entry.Offset==UInt32.MaxValue)throw new InvalidDataException("ZIP64 and split ZIP entries are unsupported");
        if(entry.Relative==null||name.EndsWith("/")||(attrs&0x410u)!=0||(mode!=0&&mode!=0x8000u))entry.Reason="unsafe_path_or_nonregular";
        else if((flags&0x2041)!=0)entry.Reason="encrypted";
        else if(method!=0&&method!=8)entry.Reason="unsupported_compression";
        else if(entry.Compressed>MaxCompressed||entry.Size>MaxOutput||(method==0&&entry.Size!=entry.Compressed)||entry.Offset+30>offset)entry.Reason="size_or_offset_limit";
        entries.Add(entry);cursor+=46+nameLen+extra+comment;
      }
      if(cursor!=central.Length)throw new InvalidDataException("Unsupported trailing ZIP directory data");
      foreach(var g in entries.Where(e=>e.Relative!=null).GroupBy(e=>e.Relative,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1))foreach(var e in g)e.Reason="duplicate_path";
      foreach(var g in entries.GroupBy(e=>e.Offset).Where(g=>g.Count()>1))foreach(var e in g)e.Reason="duplicate_offset";
      string fingerprint;using(var sha=SHA256.Create()){
        byte[] prefix=Encoding.UTF8.GetBytes(source.Identity+":"+source.Length+":");
        sha.TransformBlock(prefix,0,prefix.Length,prefix,0);sha.TransformFinalBlock(central,0,central.Length);
        fingerprint=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
      }
      string directoryHash;
      using(var sha=SHA256.Create()){
        sha.TransformBlock(central,0,central.Length,central,0);sha.TransformFinalBlock(tail,end,tail.Length-end);directoryHash=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
      }
      return new Index{Central=offset,CentralLength=length,Entries=entries.ToArray(),Fingerprint=fingerprint,DirectoryHash=directoryHash};
    }
    static readonly uint[] CrcTable=MakeTable();
    static uint[] MakeTable(){
      var table=new uint[256];for(uint i=0;i<256;i++){uint c=i;for(int bit=0;bit<8;bit++)c=(c&1)!=0?0xedb88320u^(c>>1):c>>1;table[i]=c;}return table;
    }
    static async Task<long> MemberOffset(Source source,Index index,Entry e,CancellationToken token){
      byte[] header=await source.Read(e.Offset,30,token).ConfigureAwait(false);
      if(U32(header,0)!=0x04034b50u||U16(header,6)!=e.Flags||U16(header,8)!=e.Method||U16(header,26)!=e.RawName.Length)throw new InvalidDataException("ZIP local and central headers differ");
      if((e.Flags&8)==0&&(U32(header,14)!=e.Crc||U32(header,18)!=e.Compressed||U32(header,22)!=e.Size))throw new InvalidDataException("ZIP local size/CRC differs from central directory");
      long start=e.Offset+30+U16(header,26)+U16(header,28);
      if(start>index.Central||e.Compressed>index.Central-start)throw new InvalidDataException("ZIP member overlaps its directory");
      if(!(await source.Read(e.Offset+30,e.RawName.Length,token).ConfigureAwait(false)).SequenceEqual(e.RawName))throw new InvalidDataException("ZIP member name differs from directory");
      return start;
    }
    static async Task<byte[]> Member(Source source,Index index,Entry e,CancellationToken token){
      long start=await MemberOffset(source,index,e,token).ConfigureAwait(false);
      return await source.Read(start,(int)e.Compressed,token).ConfigureAwait(false);
    }
    static async Task<bool> MemberValid(byte[] packed,Entry e,CancellationToken token){
      try{
        using(var memory=new MemoryStream(packed,false))
        using(var decoded=e.Method==0?(Stream)memory:new DeflateStream(memory,CompressionMode.Decompress,true)){
          byte[] bytes=new byte[65536];long total=0;uint crc=UInt32.MaxValue;
          while(true){token.ThrowIfCancellationRequested();int n=await decoded.ReadAsync(bytes,0,bytes.Length,token).ConfigureAwait(false);if(n==0)break;
            total+=n;if(total>e.Size)return false;
            for(int i=0;i<n;i++)crc=CrcTable[(crc^bytes[i])&255]^(crc>>8);
          }
          return total==e.Size&&(crc^UInt32.MaxValue)==e.Crc;
        }
      }catch(InvalidDataException){return false;}catch(IOException){return false;}
    }
    async Task<object> RepairCore(object input,object local,CancellationToken token){
      string expected=J.Str(input,"sha256").Trim().ToLowerInvariant(),id=J.Str(input,"taskId");
      if(!Regex.IsMatch(expected,@"^[0-9a-f]{64}$"))throw new ArgumentException("Enter a trusted whole-file SHA-256 from the publisher");
      if(id.Length==0||J.Str(local,"id")!=id)throw new ArgumentException("Choose a local ZIP download");
      string original=Path.GetFullPath(J.Str(local,"filePath")),status=J.Str(local,"status");
      if(!Path.GetExtension(original).Equals(".zip",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Only a classic single ZIP can be repaired");
      string path=status=="completed"?original:original+".pulse-part";
      if(status!="completed"&&(status!="error"||J.Num(local,"size")<=0||J.Num(local,"downloaded")!=J.Num(local,"size")))throw new InvalidOperationException("Choose a completed ZIP or a fully received failed ZIP");
      string root=Path.GetDirectoryName(original);CheckFolders(root);
      if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new FileNotFoundException("ZIP data is not available");
      string tag=Guid.NewGuid().ToString("N");string temp=Path.Combine(root,".baran-repair-"+tag+".tmp"),final=Path.Combine(root,J.SafeName(Path.GetFileNameWithoutExtension(original))+" repaired-"+tag.Substring(0,12)+".zip");
      bool created=false,published=false;
      try{
        using(var source=new Local(path)){
          if(source.Length>512L*MiB)throw new InvalidDataException("Local ZIP repair limit is 512 MiB");
          if(status!="completed"&&source.Length!=J.Num(local,"size"))throw new InvalidDataException("Saved ZIP is incomplete");
          var probe=await network.Probe(J.Url(J.Str(input,"url")).AbsoluteUri,null,token).ConfigureAwait(false);
          string etag=J.Str(probe,"etag");long size=J.Num(probe,"size");
          if(!J.Bool(probe,"resumable")||size!=source.Length||!Regex.IsMatch(etag??"","^\"[^\"\\r\\n]*\"$"))throw new InvalidDataException("Repair source must confirm identical size, strong ETag and Range");
          using(var remote=new Remote(network,J.Str(probe,"finalUrl"),etag,size)){
            var localIndex=await DirectoryOf(source,token).ConfigureAwait(false);var remoteIndex=await DirectoryOf(remote,token).ConfigureAwait(false);
            if(localIndex.Central!=remoteIndex.Central||localIndex.CentralLength!=remoteIndex.CentralLength||localIndex.DirectoryHash!=remoteIndex.DirectoryHash)throw new InvalidDataException("Remote ZIP directory/version differs; original preserved");
            var entries=localIndex.Entries.OrderBy(e=>e.Offset).ToArray();
            if(entries.Length==0||entries.Any(e=>e.Reason.Length>0||(e.Flags&8)!=0)||entries.Sum(e=>e.Size)>MaxOutput)throw new InvalidDataException("Repair requires bounded regular entries without descriptors, encryption or unsafe paths");
            var fixes=new List<Tuple<Entry,long>>();
            long previousEnd=0;
            foreach(var e in entries){
              token.ThrowIfCancellationRequested();long offset=await MemberOffset(source,localIndex,e,token).ConfigureAwait(false);
              if(e.Offset<previousEnd)throw new InvalidDataException("Overlapping ZIP entries cannot be repaired");
              previousEnd=offset+e.Compressed;
              if(!await MemberValid(await source.Read(offset,(int)e.Compressed,token).ConfigureAwait(false),e,token).ConfigureAwait(false))fixes.Add(Tuple.Create(e,offset));
            }
            if(fixes.Sum(x=>x.Item1.Compressed)>128L*MiB)throw new InvalidDataException("Damaged ranges exceed repair limit; download a fresh copy");
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,true)){
              created=true;
              for(long pos=0;pos<source.Length;){int n=(int)Math.Min(MiB,source.Length-pos);byte[] bytes=await source.Read(pos,n,token).ConfigureAwait(false);await output.WriteAsync(bytes,0,n,token).ConfigureAwait(false);pos+=n;}
              foreach(var fix in fixes){
                var e=fix.Item1;long offset=fix.Item2;
                long remoteOffset=await MemberOffset(remote,remoteIndex,remoteIndex.Entries[e.Id],token).ConfigureAwait(false);
                if(remoteOffset!=offset||!(await source.Read(e.Offset,(int)(offset-e.Offset),token).ConfigureAwait(false)).SequenceEqual(await remote.Read(e.Offset,(int)(offset-e.Offset),token).ConfigureAwait(false)))throw new InvalidDataException("Remote ZIP local header/offset differs; original preserved");
                byte[] packed=await remote.Read(offset,(int)e.Compressed,token).ConfigureAwait(false);
                if(!await MemberValid(packed,e,token).ConfigureAwait(false))throw new InvalidDataException("Replacement member failed CRC32");
                output.Position=offset;await output.WriteAsync(packed,0,packed.Length,token).ConfigureAwait(false);
              }
              output.Flush(true);output.Position=0;string actual;
              using(var sha=SHA256.Create()){
                byte[] bytes=new byte[65536];int n;while((n=await output.ReadAsync(bytes,0,bytes.Length,token).ConfigureAwait(false))>0){sha.TransformBlock(bytes,0,n,bytes,0);}
                sha.TransformFinalBlock(new byte[0],0,0);actual=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
              }
              if(actual!=expected)throw new InvalidDataException("Repaired ZIP SHA-256 does not match the trusted digest; original preserved");
            }
            token.ThrowIfCancellationRequested();CheckFolders(root);InternetMark.Apply(temp);File.Move(temp,final);published=true;
            return J.Obj("path",final,"directory",root,"sha256",expected,"repairedEntries",fixes.Count,"repairedBytes",fixes.Sum(x=>x.Item1.Compressed));
          }
        }
      }finally{if(created&&!published&&File.Exists(temp))try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    static void CheckFolders(string directory){
      var info=new DirectoryInfo(directory);while(info!=null){if(info.Exists&&(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("ZIP extraction into a reparse point is refused");info=info.Parent;}
    }
    async Task<object> Extract(Source source,Index index,object input,CancellationToken token){
      var raw=J.Get(input,"ids");
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new ArgumentException("Select ZIP entries");
      var ids=J.List(raw).Select(Convert.ToInt32).Distinct().ToArray();
      if(ids.Length<1||ids.Length>128||ids.Any(id=>id<0||id>=index.Entries.Length))throw new ArgumentException("Select 1–128 ZIP entries");
      var entries=ids.Select(i=>index.Entries[i]).ToArray();
      if(entries.Any(e=>e.Reason.Length>0)||entries.Sum(e=>e.Size)>MaxOutput||entries.Sum(e=>e.Compressed)>128L*MiB)throw new InvalidDataException("Selection includes an unsafe, unsupported or oversized ZIP member");
      string root=Path.GetFullPath(J.Str(input,"destination",J.Str(store.Settings,"downloadDir")));
      CheckFolders(root);System.IO.Directory.CreateDirectory(root);CheckFolders(root);
      string tag=Guid.NewGuid().ToString("N");string staging=Path.Combine(root,".baran-zip-stage-"+tag),final=Path.Combine(root,"Baran ZIP-"+tag.Substring(0,12));
      bool published=false;
      try{
        System.IO.Directory.CreateDirectory(staging);CheckFolders(staging);
        foreach(var e in entries){
          token.ThrowIfCancellationRequested();
          byte[] packed=await Member(source,index,e,token).ConfigureAwait(false);
          string target=Path.GetFullPath(Path.Combine(staging,e.Relative));
          if(!target.StartsWith(staging+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||target.Length>250)throw new InvalidDataException("Unsafe or excessive ZIP output path");
          string folder=Path.GetDirectoryName(target);CheckFolders(folder);System.IO.Directory.CreateDirectory(folder);CheckFolders(folder);
          using(var memory=new MemoryStream(packed,false))
          using(var decoded=e.Method==0?(Stream)memory:new DeflateStream(memory,CompressionMode.Decompress,true))
          using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
            long total=0;uint crc=UInt32.MaxValue;byte[] buffer=new byte[65536];
            while(true){
              token.ThrowIfCancellationRequested();int n=await decoded.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false);if(n==0)break;
              total+=n;if(total>e.Size)throw new InvalidDataException("ZIP member expanded beyond declared size");
              for(int i=0;i<n;i++)crc=CrcTable[(crc^buffer[i])&255]^(crc>>8);
              await output.WriteAsync(buffer,0,n,token).ConfigureAwait(false);
            }
            if(total!=e.Size||(crc^UInt32.MaxValue)!=e.Crc)throw new InvalidDataException("ZIP member failed size or CRC32 validation");
            output.Flush(true);
          }
          InternetMark.Apply(target);
        }
        token.ThrowIfCancellationRequested();System.IO.Directory.Move(staging,final);published=true;
        return J.Obj("directory",final,"count",entries.Length,"bytes",entries.Sum(e=>e.Size));
      }finally{
        if(!published&&System.IO.Directory.Exists(staging))try{System.IO.Directory.Delete(staging,true);}catch(IOException){}catch(UnauthorizedAccessException){}
      }
    }
  }
}
