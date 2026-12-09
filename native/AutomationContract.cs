using System;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public static class AutomationContract {
    public const int Limit=256*1024;
    public static string PipeName { get { return "baran-automation-"+WindowsIdentity.GetCurrent().User.Value; } }
    static async Task ReadExactly(Stream stream,byte[] buffer,CancellationToken token) {
      int pos=0;
      while(pos<buffer.Length){int read=await stream.ReadAsync(buffer,pos,buffer.Length-pos,token).ConfigureAwait(false);if(read==0)throw new EndOfStreamException();pos+=read;}
    }
    public static async Task<object> Read(Stream stream,CancellationToken token){
      var header=new byte[4];await ReadExactly(stream,header,token).ConfigureAwait(false);
      int length=BitConverter.ToInt32(header,0);if(length<1||length>Limit)throw new InvalidDataException("Automation message exceeds its limit");
      var body=new byte[length];await ReadExactly(stream,body,token).ConfigureAwait(false);return J.Decode(Encoding.UTF8.GetString(body));
    }
    public static async Task Write(Stream stream,object value,CancellationToken token){
      byte[] body=Encoding.UTF8.GetBytes(J.Encode(value));if(body.Length>Limit)throw new InvalidDataException("Automation response exceeds its limit");
      byte[] header=BitConverter.GetBytes(body.Length);
      await stream.WriteAsync(header,0,header.Length,token).ConfigureAwait(false);await stream.WriteAsync(body,0,body.Length,token).ConfigureAwait(false);await stream.FlushAsync(token).ConfigureAwait(false);
    }
  }
}
