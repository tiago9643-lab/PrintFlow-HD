using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace PrintFlowHD {
  sealed class BridgeSnapshot {
    public DateTime Contact,LastRoute;
    public string Status,Details;
  }
  sealed class ChromeBridgeServer:IDisposable {
    sealed class Settings {
      public SmartConfig Config;public bool Enabled;public CancellationToken Token;
    }
    volatile Settings settings=new Settings{Config=new SmartConfig(),Enabled=false};
    volatile BridgeSnapshot snapshot=new BridgeSnapshot{Status="Aguardando extensão do Chrome.",Details=""};
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    Thread worker;
    public BridgeSnapshot Snapshot{get{return snapshot;}}
    public void Configure(SmartConfig config,bool enabled,CancellationToken token){
      settings=new Settings{Config=config,Enabled=enabled,Token=token};
    }
    public void Start(){
      if(worker!=null)return;
      worker=new Thread(Listen){IsBackground=true,Name="PrintFlow Chrome bridge"};worker.Start();
    }
    void Listen(){
      while(!stop.IsCancellationRequested){
        try{
          PipeSecurity sec=new PipeSecurity();
          using(var i=WindowsIdentity.GetCurrent()){
            if(i.User==null)throw new IOException("Usuário não identificado.");
            sec.SetAccessRuleProtection(true,false);
            sec.AddAccessRule(new PipeAccessRule(i.User,PipeAccessRights.FullControl,AccessControlType.Allow));
          }
          using(var pipe=new NamedPipeServerStream(ChromeBridgeProtocol.PipeName(),PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,8192,8192,sec)){
            var ar=pipe.BeginWaitForConnection(null,null);
            using(var wait=ar.AsyncWaitHandle){
              if(WaitHandle.WaitAny(new[]{wait,stop.Token.WaitHandle})!=0){pipe.Dispose();break;}
              pipe.EndWaitForConnection(ar);
            }
            using(stop.Token.Register(()=>{try{pipe.Dispose();}catch{}})){
              var data=ChromeBridgeProtocol.ReadFrame(pipe);
              var reply=Handle(ChromeBridgeProtocol.Command(data));
              ChromeBridgeProtocol.WriteFrame(pipe,reply);
            }
          }
        }catch(Exception){
          if(stop.IsCancellationRequested)break;
          Thread.Sleep(200);
        }
      }
    }
    static string SafeRules(string value,string fallback){return string.IsNullOrWhiteSpace(value)?fallback:value.Length<=1000?value:value.Substring(0,1000);}
    byte[] Handle(string command){
      if(command=="")return ChromeBridgeProtocol.Error("Mensagem não permitida.");
      var s=settings;var old=snapshot;var now=DateTime.UtcNow;
      snapshot=new BridgeSnapshot{Contact=now,LastRoute=old.LastRoute,Status=old.Status,Details=old.Details};
      try{
        if(command=="config"){
          bool enabled=s.Enabled&&!s.Token.IsCancellationRequested&&WindowsRouting.Enabled();
          return ChromeBridgeProtocol.Json(new {type="config",enabled=enabled,a4Rules=SafeRules(s.Config.A4Rules,SmartRules.DefaultA4),thermalRules=SafeRules(s.Config.ThermalRules,SmartRules.DefaultThermal),status=enabled?"Extensão conectada.":"Ative a aba Inteligente no PrintFlow HD."});
        }
        if(!s.Enabled||s.Token.IsCancellationRequested)return ChromeBridgeProtocol.Error("Ative a aba Inteligente no PrintFlow HD.");
        s.Token.ThrowIfCancellationRequested();
        if(command=="idle"||!ChromeAssist.IsChromeForeground()){
          if(!ChromeAssist.IsChromeForeground())WindowsRouting.Restore();
          return ChromeBridgeProtocol.Json(new {type="result",ok=true,status="Aguardando documento ativo no Chrome.",route="unknown"});
        }
        if(command=="unknown"){
          // Give a newly opening PDF a moment to expose its title/path.
          if(now-old.LastRoute>=TimeSpan.FromSeconds(3))WindowsRouting.Restore();
          snapshot=new BridgeSnapshot{Contact=now,LastRoute=old.LastRoute,Status="Extensão conectada. Documento não identificado.",Details=old.Details};
          return ChromeBridgeProtocol.Json(new {type="result",ok=true,status="Documento não identificado.",route="unknown"});
        }
        var route=command=="a4"?SmartRoute.A4:SmartRoute.Thermal;
        string target=WindowsRouting.Target(route,s.Config);
        if(string.IsNullOrWhiteSpace(target))return ChromeBridgeProtocol.Error("Impressora não configurada.");
        s.Token.ThrowIfCancellationRequested();
        if(!ChromeAssist.IsChromeForeground())return ChromeBridgeProtocol.Error("Chrome fora de foco.");
        string actual=WindowsRouting.Route(target,s.Token);
        string details=(route==SmartRoute.A4?"DANFE / A4":"Cupom / Pix")+" | Padrão Windows confirmado: "+actual;
        snapshot=new BridgeSnapshot{Contact=now,LastRoute=now,Status="Extensão conectada. Destino preparado antes da prévia.",Details=details};
        return ChromeBridgeProtocol.Json(new {type="result",ok=true,status=details,route=command});
      }catch(Exception e){
        string description="Falha no modo Windows: "+e.Message;
        snapshot=new BridgeSnapshot{Contact=now,LastRoute=old.LastRoute,Status=description,Details=old.Details};
        return ChromeBridgeProtocol.Error(description);
      }
    }
    public void Maintain(CancellationToken token){
      token.ThrowIfCancellationRequested();
      var view=snapshot;
      if(!ChromeAssist.IsChromeForeground()||DateTime.UtcNow-view.Contact>TimeSpan.FromSeconds(12))WindowsRouting.Restore();
    }
    public void Dispose(){
      stop.Cancel();
      if(worker!=null)worker.Join(1000);
    }
  }
}
