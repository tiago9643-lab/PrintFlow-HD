using System;
using System.IO;
namespace PrintFlowHD {
  static class StartupPolicyTests {
    static void Expect(bool b,string name){if(!b)throw new Exception("Falhou: "+name);}
    static void Main(){
      string dir=Path.Combine(Path.GetTempPath(),"PrintFlowStartup-"+Guid.NewGuid().ToString("N"));
      string path=Path.Combine(dir,"settings.txt");
      try{
        var p=new Preferences(path);
        Expect(!StartupPolicy.AutoEnabled(p),"instalação nova não inicia");
        Expect(!StartupPolicy.IsServer(p),"cliente não é servidor");
        Expect(!StartupPolicy.StartOnOpen(p,false),"cliente pode fechar o app");
        Expect(StartupPolicy.EnableOnStart(p),"primeiro início explícito ativa o automático");
        p.Set("clientIP","192.168.10.196");p.Save();
        p=new Preferences(path);
        Expect(!StartupPolicy.StartOnOpen(p,false),"IP do servidor em cliente não ativa listener");
        p.Set("serverRole","1");p.Set("autoServer","1");p.Set("serverAutoChoice","1");p.Save();
        p=new Preferences(path);
        Expect(StartupPolicy.IsServer(p)&&StartupPolicy.AutoEnabled(p)&&StartupPolicy.StartOnOpen(p,false),"servidor persistido inicia ao abrir/logon");
        p.Set("autoServer","0");p.Set("serverAutoChoice","0");p.Save();
        p=new Preferences(path);
        Expect(StartupPolicy.IsServer(p)&&!StartupPolicy.StartOnOpen(p,false)&&!StartupPolicy.EnableOnStart(p),"respeita desativação manual");
        Expect(StartupPolicy.StartOnOpen(p,true),"retoma servidor ativo após atualização");
        var legacy=new Preferences(Path.Combine(dir,"legacy.txt"));legacy.Set("autoServer","1");legacy.Save();
        Expect(StartupPolicy.IsServer(new Preferences(Path.Combine(dir,"legacy.txt"))),"migração do servidor antigo");
      }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
      Console.WriteLine("9 testes de inicialização passaram.");
    }
  }
}
