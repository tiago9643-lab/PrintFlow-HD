using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Text;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace PrintFlowHD {
  static class ChromeBridgeTests {
    static int count;
    static void Expect(bool b,string description){if(!b)throw new Exception("Falhou: "+description);count++;}
    static void Main(){
      Expect(ChromeBridgeProtocol.Command(Encoding.UTF8.GetBytes("{\"type\":\"route\",\"route\":\"a4\"}"))=="a4","categoria A4");
      Expect(ChromeBridgeProtocol.Command(Encoding.UTF8.GetBytes("{\"type\":\"route\",\"route\":\"thermal\"}"))=="thermal","categoria térmica");
      Expect(ChromeBridgeProtocol.Command(Encoding.UTF8.GetBytes("{\"type\":\"route\",\"route\":\"a4\",\"url\":\"teste\"}"))=="","URLs e dados extras rejeitados");
      Expect(ChromeBridgeProtocol.Command(Encoding.UTF8.GetBytes("{\"type\":\"route\",\"route\":\"arbitrario\"}"))=="","comando desconhecido rejeitado");
      using(var ms=new MemoryStream()){
        byte[] original=ChromeBridgeProtocol.Json(new {type="config"});
        ChromeBridgeProtocol.WriteFrame(ms,original);ms.Position=0;
        Expect(ChromeBridgeProtocol.Command(ChromeBridgeProtocol.ReadFrame(ms))=="config","mensagem enquadrada");
      }
      bool oversized=false;
      using(var ms=new MemoryStream(BitConverter.GetBytes(9000))){try{ChromeBridgeProtocol.ReadFrame(ms);}catch(IOException){oversized=true;}}
      Expect(oversized,"limite de tamanho");
      // Process.StandardInput uses Console.InputEncoding by default in the
      // Framework; use UTF-8 without a preamble for the binary protocol.
      Console.InputEncoding=new UTF8Encoding(false);
      using(var bridge=new ChromeBridgeServer()){
        bridge.Configure(new SmartConfig{A4Rules="DANFE",ThermalRules="PIX"},false,CancellationToken.None);
        bridge.Start();
        var info=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PrintFlowChromeBridge.exe"),ChromeBridgeIdentity.Origin){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
        var inputEncoding=typeof(ProcessStartInfo).GetProperty("StandardInputEncoding");
        if(inputEncoding!=null)inputEncoding.SetValue(info,new UTF8Encoding(false),null);
        using(var p=Process.Start(info)){
          try{
            ChromeBridgeProtocol.WriteFrame(p.StandardInput.BaseStream,ChromeBridgeProtocol.Json(new {type="config"}));
            var task=System.Threading.Tasks.Task.Run(()=>ChromeBridgeProtocol.ReadFrame(p.StandardOutput.BaseStream));
            Expect(task.Wait(5000),"host nativo respondeu em tempo");
            Expect(task.Result!=null,"host enviou quadro: "+(p.HasExited?p.StandardError.ReadToEnd():"sem quadro"));
            var r=new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(task.Result)) as Dictionary<string,object>;
            Expect(r!=null&&object.Equals(r["type"],"config")&&object.Equals(r["enabled"],false)&&object.Equals(r["a4Rules"],"DANFE"),"host nativo ligado ao pipe local e regras recebidas");
            ChromeBridgeProtocol.WriteFrame(p.StandardInput.BaseStream,ChromeBridgeProtocol.Json(new {type="route",route="a4"}));
            var routeTask=System.Threading.Tasks.Task.Run(()=>ChromeBridgeProtocol.ReadFrame(p.StandardOutput.BaseStream));
            Expect(routeTask.Wait(5000),"pedido de rota respondido");
            Expect(routeTask.Result!=null,"host enviou resposta de rota");
            var result=new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(routeTask.Result)) as Dictionary<string,object>;
            Expect(result!=null&&object.Equals(result["ok"],false),"não altera impressora quando assistente desativado");
          }finally{p.StandardInput.Close();if(!p.WaitForExit(2000)){p.Kill();p.WaitForExit();}}
        }
      }
      Console.WriteLine(count+" testes da ponte local do Chrome passaram.");
    }
  }
}
