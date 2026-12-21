using System;
using System.Drawing.Printing;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
namespace PrintFlowHD {
  static class WindowsRoutingTests {
    static int count;
    static void Expect(bool b,string msg){if(!b)throw new Exception("Falhou: "+msg);count++;}
    static object Read(string path,string name){using(var key=Registry.CurrentUser.OpenSubKey(path))return key==null?null:key.GetValue(name);}
    static void Main(){
      string sid="S-1-5-21-111-222-333-1001";
      string add=WindowsRouting.PolicyArguments(sid,true),remove=WindowsRouting.PolicyArguments(sid,false);
      Expect(add==@"add ""HKEY_USERS\S-1-5-21-111-222-333-1001\Software\Policies\Google\Chrome"" /v PrintPreviewUseSystemDefaultPrinter /t REG_DWORD /d 1 /f","elevação limitada à política do usuário");
      Expect(remove==@"delete ""HKEY_USERS\S-1-5-21-111-222-333-1001\Software\Policies\Google\Chrome"" /v PrintPreviewUseSystemDefaultPrinter /f","remoção limitada ao mesmo valor");
      bool rejected=false;try{WindowsRouting.PolicyArguments("S-1-5-21 & other",true);}catch(System.IO.IOException){rejected=true;}Expect(rejected,"identidade inválida rejeitada");
      const string chrome=@"Software\Policies\Google\Chrome",win=@"Software\Microsoft\Windows NT\CurrentVersion\Windows";
      const string cp="PrintPreviewUseSystemDefaultPrinter",wp="LegacyDefaultPrinterMode";
      // Run inside the clean ephemeral Windows runner. Never print a job.
      // Windows may initialize its own printer-management value on the first
      // GetDefaultPrinter call; snapshot after that initialization.
      string original=WindowsRouting.Current();
      var printers=PrinterSettings.InstalledPrinters.Cast<string>().ToArray();
      object beforeChrome=Read(chrome,cp),beforeWin=Read(win,wp);
      bool activated=false,switched=false;
      try{
        WindowsRouting.Enable();activated=true;
        Expect(WindowsRouting.Enabled(),"modo ativo");
        Expect(object.Equals(Read(chrome,cp),1),"política Chrome 1");
        Expect(object.Equals(Read(win,wp),beforeWin),"não altera gerenciamento de padrão do Windows");
        var alternative=printers.FirstOrDefault(x=>!string.Equals(x,original,StringComparison.OrdinalIgnoreCase));
        if(!string.IsNullOrWhiteSpace(original)&&!string.IsNullOrWhiteSpace(alternative)){
          Expect(WindowsRouting.Route(alternative,CancellationToken.None)==alternative,"alterna padrão nativo sem imprimir");switched=true;
          Expect(string.Equals(WindowsRouting.Current(),alternative,StringComparison.OrdinalIgnoreCase),"confirma padrão nativo");
          WindowsRouting.Restore();
          Expect(string.Equals(WindowsRouting.Current(),original,StringComparison.OrdinalIgnoreCase),"restaura padrão original");
        }else Console.WriteLine("Runner não possui duas filas instaladas; teste de alternância nativa omitido.");
      }finally{if(activated)WindowsRouting.Disable();}
      Expect(!WindowsRouting.Enabled(),"modo desativado");
      Expect(object.Equals(Read(chrome,cp),beforeChrome),"política Chrome restaurada");
      object afterWin=Read(win,wp);
      Console.WriteLine("Configuração Windows anterior: "+(beforeWin??"(ausente)")+"; após desativar: "+(afterWin??"(ausente)"));
      if(!switched)Expect(object.Equals(afterWin,beforeWin),"gerenciamento Windows preservado");
      else Expect(string.Equals(WindowsRouting.Current(),original,StringComparison.OrdinalIgnoreCase),"padrão anterior preservado após desativar");
      Console.WriteLine(count+" testes do modo Windows passaram.");
    }
  }
}
