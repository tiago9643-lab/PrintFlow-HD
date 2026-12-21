using System;
using System.IO;
using System.IO.Pipes;
using System.Text;

namespace PrintFlowHD {
  static class ChromeBridgeHost {
    static void Main(string[] args){
      // Chrome supplies the extension's origin. The manifest also restricts it.
      if(args.Length<1||!string.Equals(args[0],ChromeBridgeIdentity.Origin,StringComparison.Ordinal)){Console.Error.WriteLine("Origem nativa não autorizada.");return;}
      using(var input=Console.OpenStandardInput())
      using(var output=Console.OpenStandardOutput()){
        try{
          byte[] data;
          while((data=ChromeBridgeProtocol.ReadFrame(input))!=null){
            byte[] reply;
            if(ChromeBridgeProtocol.Command(data)=="")reply=ChromeBridgeProtocol.Error("Mensagem não permitida.");
            else{
              try{
                using(var pipe=new NamedPipeClientStream(".",ChromeBridgeProtocol.PipeName(),PipeDirection.InOut)){
                  pipe.Connect(800);
                  ChromeBridgeProtocol.WriteFrame(pipe,data);
                  reply=ChromeBridgeProtocol.ReadFrame(pipe);
                  if(reply==null)reply=ChromeBridgeProtocol.Error("PrintFlow HD não respondeu.");
                }
              }catch{reply=ChromeBridgeProtocol.Error("PrintFlow HD não está disponível. Abra ou inicie com o Windows.");}
            }
            ChromeBridgeProtocol.WriteFrame(output,reply);
          }
        }catch(IOException ex){Console.Error.WriteLine("Canal nativo encerrado: "+ex.Message);}
      }
    }
  }
}
