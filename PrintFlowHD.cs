using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Linq;
using Microsoft.Win32;

namespace PrintFlowHD {
  static class Program {
    [STAThread] static void Main(string[] args) {
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      bool startup=args.Any(a=>string.Equals(a,"--startup",StringComparison.OrdinalIgnoreCase));
      bool resume=args.Any(a=>string.Equals(a,"--resume-server",StringComparison.OrdinalIgnoreCase));
      string tag="Local\\PrintFlowHD-App";
      try{
        if(args.Any(a=>string.Equals(a,"--restore-print-defaults",StringComparison.OrdinalIgnoreCase))){
          WindowsRouting.Disable(true);return;
        }
        if(startup&&!resume&&!StartupPolicy.AutoEnabled(new Preferences())&&!SmartPolicy.RunAtLogon(new Preferences())){
          // Remove only this executable's obsolete logon entry; clients print
          // via the Windows TCP/IP queue and need no foreground or background app.
          if(StartupRegistration.Enabled())StartupRegistration.Set(false);
          return;
        }
        bool first;
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,tag+"-show"))
        using(var mutex=new Mutex(true,tag+"-mutex",out first)){
          if(!first){if(!startup)show.Set();return;}
          using(var form=new MainForm(startup,resume)){
            var stableHandle=form.Handle;
            var watch=ThreadPool.RegisterWaitForSingleObject(show,(o,t)=>{
              try{if(form.IsHandleCreated&&!form.IsDisposed)form.BeginInvoke(new Action(form.RestoreWindow));}catch(InvalidOperationException){}
            },null,Timeout.Infinite,false);
            try{Application.Run(form);}finally{watch.Unregister(null);}
          }
          mutex.ReleaseMutex();
        }
        if(Updater.PendingPath!=null)Process.Start(new ProcessStartInfo(Updater.PendingPath,Updater.PendingArguments){UseShellExecute=true});
      }catch(Exception e){MessageBox.Show("Não foi possível abrir o PrintFlow HD: "+e.Message,"PrintFlow HD",MessageBoxButtons.OK,MessageBoxIcon.Error);}
    }
  }
  static class StartupPolicy {
    public static bool AutoEnabled(Preferences p){return p.Get("autoServer")=="1";}
    public static bool IsServer(Preferences p){return p.Get("serverRole")=="1"||AutoEnabled(p);}
    public static bool EnableOnStart(Preferences p){return p.Get("serverAutoChoice","1")!="0";}
    public static bool StartOnOpen(Preferences p,bool resume){return resume||AutoEnabled(p);}
  }
  static class StartupRegistration {
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name="PrintFlowHD";
    public static string Command(){return "\""+Application.ExecutablePath+"\" --startup";}
    public static bool Enabled(){
      using(var key=Registry.CurrentUser.OpenSubKey(Key)){
        return key!=null&&string.Equals(key.GetValue(Name) as string,Command(),StringComparison.OrdinalIgnoreCase);
      }
    }
    public static bool Exists(){
      using(var key=Registry.CurrentUser.OpenSubKey(Key)){return key!=null&&key.GetValue(Name)!=null;}
    }
    public static void Set(bool on){
      using(var key=Registry.CurrentUser.CreateSubKey(Key)){
        if(key==null)throw new IOException("Não foi possível abrir as configurações de inicialização.");
        if(on){
          string command=Command();
          if(command.Length>260)throw new IOException("Mova o PrintFlow para uma pasta de caminho mais curto.");
          key.SetValue(Name,command,RegistryValueKind.String);
        }else key.DeleteValue(Name,false);
      }
      if(Enabled()!=on)throw new IOException("Não foi possível confirmar a alteração de inicialização.");
    }
  }

  static class BrowserTools {
    public static readonly string[] Names={"Microsoft Edge","Google Chrome","Mozilla Firefox","Navegador padrão do Windows"};
    public static string Validate(string text){
      Uri u;
      if(!Uri.TryCreate(text.Trim(),UriKind.Absolute,out u)||(u.Scheme!="http"&&u.Scheme!="https")||string.IsNullOrWhiteSpace(u.Host))
        throw new IOException("Informe um endereço válido começando com http:// ou https://.");
      if(!string.IsNullOrEmpty(u.UserInfo)||u.AbsoluteUri.IndexOf('"')>=0||u.AbsoluteUri.IndexOf('\r')>=0||u.AbsoluteUri.IndexOf('\n')>=0)throw new IOException("Endereço inválido.");
      return u.AbsoluteUri;
    }
    static string Locate(string exe,string relative){
      foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})
        foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
          try{using(var root=RegistryKey.OpenBaseKey(hive,view))
          using(var key=root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\"+exe)){
            if(key!=null){string candidate=key.GetValue("") as string;if(candidate!=null&&File.Exists(candidate.Trim('"')))return candidate.Trim('"');}
          }}catch{}
        }
      foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
        var candidate=Path.Combine(Environment.GetFolderPath(folder),relative);
        if(File.Exists(candidate))return candidate;
      }
      throw new IOException("Navegador escolhido não encontrado. Instale-o ou selecione outro.");
    }
    public static void OpenChromeExtensions(){
      if(WindowsTools.IsAdmin())throw new IOException("Abra o PrintFlow HD em modo comum.");
      string exe=Locate("chrome.exe",@"Google\Chrome\Application\chrome.exe");
      Process.Start(new ProcessStartInfo(exe,"chrome://extensions"){UseShellExecute=false});
    }
    public static void Open(string browser,string text){
      string address=Validate(text);
      if(WindowsTools.IsAdmin())throw new IOException("Para abrir sites com segurança, use o PrintFlow HD em modo comum. Saia pelo ícone e reabra sem Executar como administrador.");
      if(browser==Names[3]){Process.Start(new ProcessStartInfo(address){UseShellExecute=true});return;}
      string exe;
      if(browser==Names[0])exe=Locate("msedge.exe",@"Microsoft\Edge\Application\msedge.exe");
      else if(browser==Names[1])exe=Locate("chrome.exe",@"Google\Chrome\Application\chrome.exe");
      else if(browser==Names[2])exe=Locate("firefox.exe",@"Mozilla Firefox\firefox.exe");
      else throw new IOException("Selecione um navegador.");
      Process.Start(new ProcessStartInfo(exe,"\""+address+"\""){UseShellExecute=false});
    }
  }

  sealed class PaperChoice {
    public PaperSize Value;
    public override string ToString(){return Value.PaperName+" ("+Math.Round(Value.Width*0.254,1)+" × "+Math.Round(Value.Height*0.254,1)+" mm)";}
  }
  sealed class ResolutionChoice {
    public PrinterResolution Value;
    public override string ToString(){
      if(Value.X>0&&Value.Y>0)return Value.X+" × "+Value.Y+" dpi";
      switch(Value.Kind){
        case PrinterResolutionKind.Draft:return "Rascunho (driver)";
        case PrinterResolutionKind.Low:return "Baixa (driver)";
        case PrinterResolutionKind.Medium:return "Média (driver)";
        case PrinterResolutionKind.High:return "Alta (driver)";
        default:return "Padrão do driver";
      }
    }
  }
  sealed class QualitySnapshot {
    public string Printer;
    public PaperChoice[] Papers;public ResolutionChoice[] Resolutions;
    public int PaperIndex,ResolutionIndex; public bool Landscape;
  }
  // Per-queue local profile, independent from the Windows driver defaults.
  sealed class QualityProfile {
    public int PaperKind,Width,Height,Kind,X,Y;public bool Landscape;
    public static string Key(string name){
      using(var sha=SHA256.Create())return "qualityProfile:"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(name.ToUpperInvariant()))).Replace("-","");
    }
    public static QualityProfile From(PaperSize paper,PrinterResolution res,bool landscape){
      return new QualityProfile{PaperKind=paper.RawKind,Width=paper.Width,Height=paper.Height,Kind=(int)res.Kind,X=res.X,Y=res.Y,Landscape=landscape};
    }
    public bool PaperMatches(PaperSize p){return p.RawKind==PaperKind&&p.Width==Width&&p.Height==Height;}
    public bool ResolutionMatches(PrinterResolution r){
      if(X>0&&Y>0)return r.X==X&&r.Y==Y;
      return (int)r.Kind==Kind&&r.X==X&&r.Y==Y;
    }
    public bool Matches(QualitySnapshot snap){
      return PaperMatches(snap.Papers[snap.PaperIndex].Value)&&ResolutionMatches(snap.Resolutions[snap.ResolutionIndex].Value)&&Landscape==snap.Landscape;
    }
    public string Serialize(){return string.Join(",",new[]{PaperKind,Width,Height,Kind,X,Y,Landscape?1:0}.Select(n=>n.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray());}
    public static QualityProfile Parse(string s){
      if(string.IsNullOrEmpty(s))return null;
      string[] a=s.Split(',');if(a.Length!=7)return null;int[] v=new int[7];
      for(int i=0;i<7;i++)if(!int.TryParse(a[i],System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out v[i]))return null;
      if(v[1]<=0||v[2]<=0||(v[6]!=0&&v[6]!=1))return null;
      return new QualityProfile{PaperKind=v[0],Width=v[1],Height=v[2],Kind=v[3],X=v[4],Y=v[5],Landscape=v[6]==1};
    }
  }
  static class QualityTools {
    [StructLayout(LayoutKind.Sequential)] struct Info9 {public IntPtr pDevMode;}
    [DllImport("winspool.drv",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool OpenPrinter(string name,out IntPtr handle,IntPtr defaults);
    [DllImport("winspool.drv",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool SetPrinter(IntPtr handle,uint level,ref Info9 info,uint command);
    [DllImport("winspool.drv",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool GetPrinter(IntPtr handle,uint level,IntPtr buffer,uint size,out uint needed);
    [DllImport("winspool.drv",CharSet=CharSet.Unicode,SetLastError=true)] static extern int DocumentProperties(IntPtr hwnd,IntPtr handle,string name,IntPtr output,IntPtr input,uint flags);
    [DllImport("winspool.drv",SetLastError=true)] static extern bool ClosePrinter(IntPtr handle);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr GlobalFree(IntPtr mem);
    const uint DM_OUT_BUFFER=2,DM_IN_PROMPT=4,DM_IN_BUFFER=8;
    const int IDOK=1,IDCANCEL=2;
    static PrinterSettings Get(string name){
      if(string.IsNullOrWhiteSpace(name))throw new IOException("Selecione a impressora.");
      var p=new PrinterSettings{PrinterName=name};
      if(!p.IsValid)throw new IOException("Impressora não disponível.");
      return p;
    }
    // Reads the persisted per-user DEVMODE directly from the spooler.
    // If no user override exists, read the global default; no global settings are written.
    static byte[] ReadDevMode(IntPtr h,uint level){
      uint need;GetPrinter(h,level,IntPtr.Zero,0,out need);
      if(need==0)throw new Win32Exception(Marshal.GetLastWin32Error());
      if(need>16*1024*1024)throw new IOException("Configuração do driver muito grande.");
      IntPtr buffer=Marshal.AllocHGlobal((int)need);
      try{
        uint actual;
        if(!GetPrinter(h,level,buffer,need,out actual))throw new Win32Exception(Marshal.GetLastWin32Error());
        IntPtr dev=Marshal.ReadIntPtr(buffer);
        if(dev==IntPtr.Zero)return null;
        long offset=dev.ToInt64()-buffer.ToInt64();
        // Unicode DEVMODE header: dmSize and dmDriverExtra at offsets 68 and 70.
        if(offset<0||offset+72>need)throw new IOException("O driver devolveu uma configuração inválida.");
        int size=(ushort)Marshal.ReadInt16(dev,68)+(ushort)Marshal.ReadInt16(dev,70);
        if(size<72||offset+size>need)throw new IOException("Tamanho DEVMODE inválido.");
        byte[] data=new byte[size];Marshal.Copy(dev,data,0,size);return data;
      }finally{Marshal.FreeHGlobal(buffer);}
    }
    static byte[] CurrentDevMode(string name){
      IntPtr h;
      if(!OpenPrinter(name,out h,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error());
      try{return ReadDevMode(h,9)??ReadDevMode(h,8);}
      finally{ClosePrinter(h);}
    }
    static void GetWithDefaults(string name,out PrinterSettings ps,out PageSettings page){
      ps=Get(name);page=ps.DefaultPageSettings;
      byte[] bytes=CurrentDevMode(name);if(bytes==null)return;
      IntPtr mem=GlobalAlloc(0x42,(UIntPtr)(uint)bytes.Length);
      if(mem==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
      try{
        IntPtr dev=GlobalLock(mem);if(dev==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        try{Marshal.Copy(bytes,0,dev,bytes.Length);}finally{GlobalUnlock(mem);}
        ps.SetHdevmode(mem);page=ps.DefaultPageSettings;page.SetHdevmode(mem);
      }finally{GlobalFree(mem);}
    }
    static bool SamePaper(PaperSize a,PaperSize b){return a.RawKind==b.RawKind&&a.Width==b.Width&&a.Height==b.Height;}
    static bool SameResolution(PrinterResolution a,PrinterResolution b){if(a.X>0&&a.Y>0&&b.X>0&&b.Y>0)return a.X==b.X&&a.Y==b.Y;return a.Kind==b.Kind&&a.X==b.X&&a.Y==b.Y;}
    public static QualitySnapshot Load(string name){
      PrinterSettings ps;PageSettings page;GetWithDefaults(name,out ps,out page);
      var papers=ps.PaperSizes.Cast<PaperSize>().ToList();var resolutions=ps.PrinterResolutions.Cast<PrinterResolution>().ToList();
      int pi=papers.FindIndex(p=>SamePaper(p,page.PaperSize));
      if(pi<0){papers.Insert(0,page.PaperSize);pi=0;}
      int ri=resolutions.FindIndex(r=>SameResolution(r,page.PrinterResolution));
      if(ri<0){resolutions.Insert(0,page.PrinterResolution);ri=0;}
      return new QualitySnapshot{Printer=name,Papers=papers.Select(v=>new PaperChoice{Value=v}).ToArray(),Resolutions=resolutions.Select(v=>new ResolutionChoice{Value=v}).ToArray(),PaperIndex=pi,ResolutionIndex=ri,Landscape=page.Landscape};
    }
    // DocumentProperties merges the public changes into the driver's private DEVMODE.
    static bool SaveValidated(string name,IntPtr input,IntPtr owner,bool prompt){
      IntPtr h=IntPtr.Zero,output=IntPtr.Zero;
      try{
        if(!OpenPrinter(name,out h,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error());
        int bytes=DocumentProperties(IntPtr.Zero,h,name,IntPtr.Zero,IntPtr.Zero,0);
        if(bytes<=0||bytes>16*1024*1024)throw new IOException("O driver não forneceu um tamanho DEVMODE válido.");
        output=Marshal.AllocHGlobal(bytes);
        uint flags=DM_OUT_BUFFER|(input!=IntPtr.Zero?DM_IN_BUFFER:0)|(prompt?DM_IN_PROMPT:0);
        int result=DocumentProperties(owner,h,name,output,input,flags);
        if(prompt&&result==IDCANCEL)return false;
        if(result!=IDOK)throw new IOException("O driver não aceitou as opções de impressão.");
        var info=new Info9{pDevMode=output};
        if(!SetPrinter(h,9,ref info,0))throw new Win32Exception(Marshal.GetLastWin32Error());
        return true;
      }finally{
        if(output!=IntPtr.Zero)Marshal.FreeHGlobal(output);
        if(h!=IntPtr.Zero)ClosePrinter(h);
      }
    }
    public static void Apply(string name,PaperSize paper,PrinterResolution res,bool landscape){
      PrinterSettings ps;PageSettings page;GetWithDefaults(name,out ps,out page);
      var current=Load(name);
      if(!current.Papers.Any(x=>SamePaper(x.Value,paper))||!current.Resolutions.Any(x=>SameResolution(x.Value,res)))
        throw new IOException("As opções da impressora mudaram. Atualize a lista antes de aplicar.");
      page.PaperSize=paper;page.PrinterResolution=res;page.Landscape=landscape;
      IntPtr hGlobal=IntPtr.Zero,dev=IntPtr.Zero;
      try{
        hGlobal=ps.GetHdevmode(page);if(hGlobal==IntPtr.Zero)throw new IOException("O driver não forneceu as opções de impressão.");
        dev=GlobalLock(hGlobal);if(dev==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        SaveValidated(name,dev,IntPtr.Zero,false);
      }finally{
        if(dev!=IntPtr.Zero)GlobalUnlock(hGlobal);
        if(hGlobal!=IntPtr.Zero)GlobalFree(hGlobal);
      }
    }
    public static bool PreferencesDialog(string name,IntPtr owner){
      PrinterSettings ps;PageSettings page;GetWithDefaults(name,out ps,out page);
      IntPtr mem=IntPtr.Zero,dev=IntPtr.Zero;
      try{
        mem=ps.GetHdevmode(page);if(mem==IntPtr.Zero)throw new IOException("O driver não forneceu as opções de impressão.");
        dev=GlobalLock(mem);if(dev==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        return SaveValidated(name,dev,owner,true);
      }finally{
        if(dev!=IntPtr.Zero)GlobalUnlock(mem);
        if(mem!=IntPtr.Zero)GlobalFree(mem);
      }
    }
    public static void Test(string name,PaperSize paper,PrinterResolution res,bool landscape){
      using(var doc=new PrintDocument()){
        doc.PrinterSettings.PrinterName=name;
        if(!doc.PrinterSettings.IsValid)throw new IOException("Impressora não disponível.");
        doc.DocumentName="PrintFlow HD - TESTE QUALIDADE (sem valor fiscal)";
        doc.PrintController=new StandardPrintController();
        doc.DefaultPageSettings.PaperSize=paper;doc.DefaultPageSettings.PrinterResolution=res;doc.DefaultPageSettings.Landscape=landscape;
        doc.DefaultPageSettings.Margins=new Margins(8,8,8,8);
        doc.PrintPage+=(sender,e)=>{
          using(var f=new Font("Arial",10,FontStyle.Bold))using(var f2=new Font("Arial",8))using(var pen=new Pen(Color.Black,1)){
            e.Graphics.DrawString("PRINTFLOW HD",f,Brushes.Black,4,3);
            e.Graphics.DrawString("Teste de qualidade — sem valor fiscal\n"+DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"),f2,Brushes.Black,new RectangleF(4,25,252,48));
            e.Graphics.DrawLine(pen,4,76,240,76);
            for(int i=0;i<8;i++)e.Graphics.FillRectangle(Brushes.Black,4+i*21,85,3+i*2,18);
            e.Graphics.DrawString("AaBb 0123456789",f2,Brushes.Black,4,112);
          }
          e.HasMorePages=false;
        };
        doc.Print();
      }
    }
  }

  static class Spool {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    class DOC { public string pDocName; public string pOutputFile; public string pDatatype; }
    [DllImport("winspool.drv", SetLastError=true, CharSet=CharSet.Unicode)] static extern bool OpenPrinter(string name, out IntPtr h, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError=true, CharSet=CharSet.Unicode)] static extern int StartDocPrinter(IntPtr h,int level,[In] DOC doc);
    [DllImport("winspool.drv", SetLastError=true)] static extern bool StartPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError=true)] static extern bool WritePrinter(IntPtr h, byte[] bytes,int count,out int written);
    [DllImport("winspool.drv", SetLastError=true)] static extern bool EndPagePrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError=true)] static extern bool EndDocPrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError=true)] static extern bool AbortPrinter(IntPtr h);
    [DllImport("winspool.drv", SetLastError=true)] static extern bool ClosePrinter(IntPtr h);
    static void Check(bool good) { if (!good) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    public static int Send(string name,byte[] bytes) {
      IntPtr h; Check(OpenPrinter(name,out h,IntPtr.Zero));
      bool started=false,success=false;
      try {
        int id=StartDocPrinter(h,1,new DOC {pDocName="PrintFlow HD",pDatatype="RAW"});
        Check(id!=0); started=true; Check(StartPagePrinter(h));
        int written; Check(WritePrinter(h,bytes,bytes.Length,out written));
        if(written!=bytes.Length) throw new IOException("O spooler aceitou somente parte dos dados.");
        Check(EndPagePrinter(h)); Check(EndDocPrinter(h)); success=true; return id;
      } finally {if(started&&!success) AbortPrinter(h); ClosePrinter(h);}
    }
  }

  sealed class Relay {
    public const int Limit=8*1024*1024;
    readonly object gate=new object();
    readonly object lifetime=new object();
    readonly SemaphoreSlim slots=new SemaphoreSlim(8,8);
    readonly Action<string> log;
    volatile TcpListener listener;
    volatile string networkError="";
    sealed class RecentFlow {
      public readonly Queue<DateTime> Times=new Queue<DateTime>();
      public DateTime LastAlert=DateTime.MinValue;
    }
    readonly Dictionary<string,RecentFlow> recent=new Dictionary<string,RecentFlow>();
    public string NetworkError {get {return networkError;}}
    public int Blocked,RepeatAlerts,BusyRejected,Queries,ShortUnknown,ConnectionChecks;
    public volatile bool SeparateQueries;
    public volatile string ProbeMode="Automático";
    readonly object probeGate=new object();
    readonly HashSet<string> captureSeen=new HashSet<string>();
    DateTime captureUntil=DateTime.MinValue;
    readonly Dictionary<string,DateTime> probeAlerts=new Dictionary<string,DateTime>();
    public void CaptureShort(){
      lock(probeGate){captureSeen.Clear();captureUntil=DateTime.UtcNow.AddSeconds(60);}
      log("CAPTURA LOCAL: fluxos de até 16 bytes por 60 s. Não compartilhe dados pessoais.");
    }
    public bool Capturing {get{lock(probeGate)return DateTime.UtcNow<captureUntil;}}
    void InspectShort(byte[] payload,string source,string kind){
      if(payload.Length>16)return;
      lock(probeGate){
        if(DateTime.UtcNow>=captureUntil||captureSeen.Count>=80)return;
        string hex=StatusProbe.Hex(payload);
        if(captureSeen.Add(source+":"+kind+":"+hex))log("CAPTURA "+kind+" | "+source+" | "+payload.Length+" bytes | HEX "+hex);
      }
    }
    void ProbeLog(string source,string desc){
      lock(probeGate){
        string key=source+":"+desc;DateTime last;
        if(probeAlerts.TryGetValue(key,out last)&&DateTime.UtcNow-last<TimeSpan.FromSeconds(15))return;
        if(probeAlerts.Count>=256)probeAlerts.Clear();
        probeAlerts[key]=DateTime.UtcNow;log("CONSULTA DE ESTADO | "+source+" | "+desc+(SeparateQueries?" | separação habilitada":" | monitoramento"));
      }
    }
    public bool Running {get {return listener!=null;}}
    public int Accepted,Failed,Active;
    public Relay(Action<string> log) {this.log=log;}
    public void Start(IPAddress address,int port,string printer) {
      TcpListener l;
      lock(lifetime){
        if(listener!=null) throw new InvalidOperationException("Pare o servidor primeiro.");
        l=new TcpListener(address,port);
        l.Server.ExclusiveAddressUse=true; l.Start(64); networkError=""; listener=l;
      }
      Task.Run(()=>AcceptLoop(l,printer));
    }
    public void Stop() {lock(lifetime){var l=listener;listener=null;if(l!=null)l.Stop();}}
    public bool TryStopIdle(){
      lock(lifetime){
        if(slots.CurrentCount!=8)return false;
        var l=listener;listener=null;if(l!=null)l.Stop();return true;
      }
    }
    void ListenerFailed(TcpListener session,Exception e) {
      lock(lifetime) {
        if(listener!=session)return;
        networkError=e.Message;listener=null;
        try{session.Stop();}catch(SocketException){}
      }
      log("FALHA DE REDE: "+e.Message+" | Verifique a rede e inicie novamente.");
    }
    async Task AcceptLoop(TcpListener l,string printer) {
      DateTime lastBusy=DateTime.MinValue;
      while(true) {
        TcpClient c;
        try {c=await l.AcceptTcpClientAsync().ConfigureAwait(false);}
        catch(ObjectDisposedException e){ListenerFailed(l,e);return;}
        catch(SocketException e){ListenerFailed(l,e);return;}
        bool admitted;
        lock(lifetime){
          if(listener!=l){c.Close();return;}
          admitted=slots.Wait(0);
        }
        if(!admitted){
          Interlocked.Increment(ref BusyRejected);
          try{c.LingerState=new LingerOption(true,0);}catch(SocketException){}
          c.Close();
          if(DateTime.UtcNow-lastBusy>=TimeSpan.FromSeconds(10)){
            lastBusy=DateTime.UtcNow;log("Servidor ocupado: limite de 8 conexões simultâneas. Confira os clientes. O servidor continua ONLINE.");
          }
          continue;
        }
        var ignored=Task.Run(()=>Receive(c,printer,l));
      }
    }
    void Receive(TcpClient c,string printer,TcpListener session) {
      Interlocked.Increment(ref Active);
      try {
        using(c) using(var stream=c.GetStream()) using(var data=new MemoryStream()) {
          var endpoint=(IPEndPoint)c.Client.RemoteEndPoint; var remote=endpoint.ToString();
          byte[] buffer=new byte[16384];
          var deadline=DateTime.UtcNow.AddSeconds(60);
          while(true){
            var remaining=deadline-DateTime.UtcNow;
            if(remaining.TotalMilliseconds<=0)throw new IOException("Tempo limite de recebimento excedido.");
            stream.ReadTimeout=(int)Math.Max(1,remaining.TotalMilliseconds);
            int n;
            try{n=stream.Read(buffer,0,buffer.Length);}
            catch(IOException){if(data.Length>0&&data.Length<=16)InspectShort(data.ToArray(),endpoint.Address.ToString(),"sem fechamento TCP");throw;}
            if(n==0)break;
            if(data.Length+n>Limit)throw new IOException("Trabalho excede 8 MB.");
            data.Write(buffer,0,n);
            // Captura apenas enquanto a opção local estiver ativa, inclusive se
            // o cliente aguardar uma resposta sem fechar o fluxo. TCP não tem
            // fronteiras de mensagem: fragmentos não são consultas confirmadas.
            if(data.Length<=16)InspectShort(data.ToArray(),endpoint.Address.ToString(),"fragmento TCP (não confirmado)");
          }
          if(data.Length==0){Interlocked.Increment(ref ConnectionChecks);return;} // teste de conexão, não imprime
          int job;
          var payload=data.ToArray();
          string source=endpoint.Address.ToString();string mode=ProbeMode;
          string probe=StatusProbe.Classify(payload,mode);
          InspectShort(payload,source,probe==null?"não identificado":probe);
          if(probe!=null){
            Interlocked.Increment(ref Queries);ProbeLog(source,probe);
            // Opção experimental: só fluxos completos, exclusivamente consultas.
            // Não inventamos resposta de hardware nem separamos em modo automático.
            if(SeparateQueries&&mode!="Automático")return;
          }else if(payload.Length<=16)Interlocked.Increment(ref ShortUnknown);
          lock(gate) {
            if(listener!=session) {
              Interlocked.Increment(ref Blocked); c.LingerState=new LingerOption(true,0);
              log("Trabalho não encaminhado: servidor parado. Confira a fila do cliente."); return;
            }
            // Repetições não provam que exista um loop: podem ser reimpressões ou consultas.
            // Monitor informativo: jamais interrompe o listener nem descarta um fluxo repetido.
            if(IsRepeat(endpoint.Address.ToString(),payload,session)) {
              Interlocked.Increment(ref RepeatAlerts);
              log("AVISO DE REPETIÇÃO | IP "+endpoint.Address+" | "+payload.Length+" bytes | Servidor continua online. Se houver duplicidade, confira a fila do cliente.");
            }
            job=Spool.Send(printer,payload);
          }
          Interlocked.Increment(ref Accepted);
          log("Trabalho #"+job+" enviado ao spooler | "+data.Length+" bytes | "+remote);
        }
      }catch(Exception e){Interlocked.Increment(ref Failed);log("FALHA: "+e.Message);}
      finally {Interlocked.Decrement(ref Active);slots.Release();}
    }
    TcpListener historySession;
    bool IsRepeat(string origin,byte[] bytes,TcpListener session) {
      if(historySession!=session){recent.Clear();historySession=session;}
      var now=DateTime.UtcNow; var cut=now.AddSeconds(-70);
      foreach(var key in recent.Keys.ToArray()){
        var q=recent[key].Times;while(q.Count>0&&q.Peek()<cut)q.Dequeue();
        if(q.Count==0)recent.Remove(key);
      }
      string digest;using(var sha=SHA256.Create())digest=origin+":"+Convert.ToBase64String(sha.ComputeHash(bytes));
      RecentFlow flow;
      if(!recent.TryGetValue(digest,out flow)){
        if(recent.Count>=512)recent.Remove(recent.OrderBy(x=>x.Value.Times.Peek()).First().Key);
        flow=new RecentFlow();recent.Add(digest,flow);
      }
      // Armazena somente as três ocorrências mais recentes por IP e resumo.
      if(flow.Times.Count>=3)flow.Times.Dequeue();
      flow.Times.Enqueue(now);
      if(flow.Times.Count<3||now-flow.LastAlert<TimeSpan.FromSeconds(70))return false;
      flow.LastAlert=now;return true;
    }
    public int LocalTest(string printer){lock(gate)return Spool.Send(printer,TestBytes());}
    public static byte[] TestBytes(){
      return new byte[]{27,64}.Concat(Encoding.ASCII.GetBytes("        PRINTFLOW HD\n--------------------------------\nTeste de impressao termica\nConexao de rede / USB\n"+DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss")+"\n--------------------------------\n\n\n")).ToArray();
    }
  }

  sealed class QueueInfo {
    public string Name,Port,IP; public int Number;
    public override string ToString(){return Name+"  —  "+IP+":"+Number;}
  }
  sealed class JobInfo {
    public uint ID; public string Name,Status;
    public override string ToString(){return "#"+ID+"  |  "+Name+"  |  "+Status;}
  }
  static class WindowsTools {
    public static bool IsAdmin(){return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);}
    static string Q(string s){return "'"+s.Replace("'","''")+"'";}
    static string Run(string script) {
      script="$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[System.Text.Encoding]::UTF8; try { "+script+" } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
      string encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
      var psi=new ProcessStartInfo("powershell.exe","-NoProfile -NonInteractive -EncodedCommand "+encoded);
      psi.UseShellExecute=false;psi.CreateNoWindow=true;psi.RedirectStandardOutput=true;psi.RedirectStandardError=true;
      psi.StandardOutputEncoding=Encoding.UTF8;psi.StandardErrorEncoding=Encoding.UTF8;
      using(var p=Process.Start(psi)){
        var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(45000)){try{p.Kill();}catch{} throw new IOException("Tempo limite do Windows. Confira se a operação foi concluída antes de repetir.");}
        Task.WaitAll(output,error);
        if(p.ExitCode!=0) throw new IOException(error.Result.Trim());
        return output.Result.Trim();
      }
    }
    public static string[] Drivers(){return Run("Get-PrinterDriver | Select-Object -ExpandProperty Name").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);}
    public static void Firewall(string ip,int port){
      string name="PrintFlow HD - "+ip+":"+port;
      string path=Application.ExecutablePath;
      Run("$name="+Q(name)+"; Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue | Remove-NetFirewallRule; New-NetFirewallRule -DisplayName $name -Direction Inbound -Action Allow -Protocol TCP -LocalAddress "+Q(ip)+" -LocalPort "+port+" -RemoteAddress LocalSubnet -Profile Private,Domain -Program "+Q(path)+" | Out-Null");
    }
    public static void Install(string ip,int port,string name,string driver) {
      string pn="PrintFlow_"+ip+"_"+port;
      Run("$pn="+Q(pn)+"; $name="+Q(name)+"; $driver="+Q(driver)+"; $ip="+Q(ip)+"; $port="+port+"; "+
        "if (-not (Get-PrinterDriver | Where-Object {$_.Name -eq $driver})) {throw 'Driver não instalado.'}; "+
        "$q=Get-Printer | Where-Object {$_.Name -eq $name}; "+
        "if ($q -and ($q.PortName -ne $pn -or $q.DriverName -ne $driver)) {throw 'Já existe uma impressora com este nome e outra configuração. Escolha outro nome.'}; "+
        "$p=Get-PrinterPort -Name $pn -ErrorAction SilentlyContinue; "+
        "$vbs=$null; "+
        "if (-not $p) {try {Add-PrinterPort -Name $pn -PrinterHostAddress $ip -PortNumber $port -ErrorAction Stop} catch {"+
        "$vbs=Get-ChildItem -LiteralPath (Join-Path $env:windir 'System32\\Printing_Admin_Scripts') -Filter 'prnport.vbs' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1; "+
        "if (-not $vbs) {throw}; "+
        "& cscript.exe //Nologo $vbs.FullName -a -r $pn -h $ip -o raw -n $port -md | Out-Null"+
        "}}; "+
        "$tcp=Get-CimInstance -ClassName Win32_TCPIPPrinterPort | Where-Object {$_.Name -eq $pn}; "+
        "if (-not $tcp) {throw 'O Windows não conseguiu criar a porta TCP/IP. Verifique o serviço Spooler de Impressão.'}; "+
        "if ($tcp.HostAddress -ne $ip -or $tcp.PortNumber -ne $port -or $tcp.Protocol -ne 1) {throw 'Porta existente com outra configuração. Não foi alterada.'}; "+
        "if ($tcp.SNMPEnabled) {"+
        "if (-not $vbs) {$vbs=Get-ChildItem -LiteralPath (Join-Path $env:windir 'System32\\Printing_Admin_Scripts') -Filter 'prnport.vbs' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1}; "+
        "if (-not $vbs) {throw 'Desative SNMP na configuração da porta PrintFlow no Windows e tente novamente.'}; "+
        "& cscript.exe //Nologo $vbs.FullName -t -r $pn -md | Out-Null; "+
        "$tcp=Get-CimInstance -ClassName Win32_TCPIPPrinterPort | Where-Object {$_.Name -eq $pn}; "+
        "if (-not $tcp -or $tcp.SNMPEnabled) {throw 'Não foi possível desativar SNMP na porta PrintFlow. Verifique a configuração da porta no Windows.'}"+
        "}; "+
        "if (-not $q) {Add-Printer -Name $name -DriverName $driver -PortName $pn -ErrorAction Stop}; "+
        "$installed=Get-Printer | Where-Object {$_.Name -eq $name -and $_.PortName -eq $pn -and $_.DriverName -eq $driver}; "+
        "if (-not $installed) {throw 'A fila de impressão não foi confirmada pelo Windows.'}");
      try{DisableBidi(new QueueInfo{Name=name,Port=pn,IP=ip,Number=port});}
      catch(Exception e){throw new IOException("Fila criada, mas o modo unidirecional não pôde ser confirmado. Abra Diagnóstico e clique Corrigir loop. "+e.Message);}
    }
    static string Decode(string b){return Encoding.UTF8.GetString(Convert.FromBase64String(b));}
    static string EncodeFunction="function Enc([string]$s) {[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($s))}; ";
    public static QueueInfo[] Queues(){
      var lines=Run(EncodeFunction+"Get-Printer | Where-Object {$_.PortName -like 'PrintFlow_*'} | ForEach-Object { (Enc $_.Name)+'|'+(Enc $_.PortName) }");
      var result=new List<QueueInfo>();
      foreach(var line in lines.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
        var v=line.Split('|');if(v.Length!=2)continue;
        string port=Decode(v[1]);var parts=port.Split('_');IPAddress ip;int n;
        if(parts.Length!=3||parts[0]!="PrintFlow"||!IPAddress.TryParse(parts[1],out ip)||!PrivateIP(ip)||!int.TryParse(parts[2],out n)||n<1024||n>65535)continue;
        result.Add(new QueueInfo{Name=Decode(v[0]),Port=port,IP=ip.ToString(),Number=n});
      }
      return result.ToArray();
    }
    static string Target(QueueInfo q){
      return "$name="+Q(q.Name)+"; $pn="+Q(q.Port)+"; "+
        "$q=Get-Printer | Where-Object {$_.Name -eq $name -and $_.PortName -eq $pn}; "+
        "if (-not $q) {throw 'Fila PrintFlow não encontrada ou configuração alterada.'}; "+
        "$w=Get-CimInstance Win32_Printer | Where-Object {$_.Name -eq $name}; "+
        "if (-not $w) {throw 'Fila não encontrada pelo Windows.'}; ";
    }
    static string PauseCommand(string verb){return "$r=Invoke-CimMethod -InputObject $w -MethodName "+verb+"; if ($r.ReturnValue -ne 0) {throw ('Windows retornou código '+$r.ReturnValue+' em "+verb+".')}; ";}
    public static void Pause(QueueInfo q){Run(Target(q)+PauseCommand("Pause"));}
    public static void Resume(QueueInfo q){Run(Target(q)+PauseCommand("Resume"));}
    public static string Configuration(QueueInfo q) {
      return Run(Target(q)+
        "$tcp=Get-CimInstance Win32_TCPIPPrinterPort | Where-Object {$_.Name -eq $pn}; "+
        "if (-not $tcp) {throw 'Porta TCP não encontrada.'}; "+
        "'Bidirecional: '+$(if($w.EnableBIDI){'ATIVO'}else{'DESATIVADO'})+'   |   SNMP: '+$(if($tcp.SNMPEnabled){'ATIVO'}else{'DESATIVADO'})+'   |   Protocolo: '+$(if($tcp.Protocol -eq 1){'RAW'}else{'LPR/outro'})");
    }
    public static void DisableBidi(QueueInfo q) {
      Run(Target(q)+
        "if ($w.EnableBIDI) {Set-CimInstance -InputObject $w -Property @{EnableBIDI=$false} -ErrorAction Stop | Out-Null}; "+
        "$w=Get-CimInstance Win32_Printer | Where-Object {$_.Name -eq $name}; "+
        "if (-not $w -or $w.EnableBIDI) {throw 'Não foi possível desativar comunicação bidirecional.'}");
    }
    public static void Repair(QueueInfo q) {
      Pause(q);
      DisableBidi(q);
      Run(Target(q)+
        "$tcp=Get-CimInstance Win32_TCPIPPrinterPort | Where-Object {$_.Name -eq $pn}; "+
        "if (-not $tcp -or $tcp.HostAddress -ne "+Q(q.IP)+" -or $tcp.PortNumber -ne "+q.Number+" -or $tcp.Protocol -ne 1) {throw 'A porta não corresponde ao endereço RAW esperado. Não será alterada.'}; "+
        "if ($tcp.SNMPEnabled) {"+
        "$vbs=Get-ChildItem -LiteralPath (Join-Path $env:windir 'System32\\Printing_Admin_Scripts') -Filter 'prnport.vbs' -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1; "+
        "if (-not $vbs) {throw 'Ferramenta nativa de configuração SNMP indisponível.'}; "+
        "& cscript.exe //Nologo $vbs.FullName -t -r $pn -md | Out-Null; "+
        "$tcp=Get-CimInstance Win32_TCPIPPrinterPort | Where-Object {$_.Name -eq $pn}; "+
        "if (-not $tcp -or $tcp.SNMPEnabled) {throw 'SNMP permanece ativado.'}}");
    }
    public static JobInfo[] Jobs(QueueInfo q){
      var lines=Run(Target(q)+EncodeFunction+"Get-PrintJob -PrinterName $name | ForEach-Object { ([string]$_.ID)+'|'+(Enc ([string]$_.DocumentName))+'|'+(Enc ([string]$_.JobStatus)) }");
      var jobs=new List<JobInfo>();
      foreach(var line in lines.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
        var v=line.Split('|');uint id;if(v.Length==3&&uint.TryParse(v[0],out id))jobs.Add(new JobInfo{ID=id,Name=Decode(v[1]),Status=Decode(v[2])});
      }
      return jobs.ToArray();
    }
    public static void Cancel(QueueInfo q,JobInfo job) {
      Run(Target(q)+"$j=Get-PrintJob -PrinterName $name -ID "+job.ID+" -ErrorAction SilentlyContinue; "+
        "if (-not $j -or $j.DocumentName -ne "+Q(job.Name)+") {throw 'Trabalho não encontrado ou alterado. Atualize a lista.'}; "+
        "Remove-PrintJob -InputObject $j -Confirm:$false");
    }
    public static void OpenProperties(QueueInfo q){
      Run(Target(q)+"'OK'");
      if(q.Name.Contains("\""))throw new IOException("Nome da fila contém aspas e não pode abrir o diálogo nativo com segurança.");
      var psi=new ProcessStartInfo("rundll32.exe","printui.dll,PrintUIEntry /p /n \""+q.Name+"\"");
      psi.UseShellExecute=false;Process.Start(psi);
    }
    public static void WindowsTest(QueueInfo q){
      // Confirm the queue still exists and maps to the expected port.
      Run(Target(q)+"'OK'");
      using(var doc=new PrintDocument()){
        doc.PrinterSettings.PrinterName=q.Name;
        if(!doc.PrinterSettings.IsValid)throw new IOException("A fila selecionada não está disponível.");
        doc.DocumentName="PrintFlow HD - TESTE WINDOWS (sem valor fiscal)";
        doc.PrintController=new StandardPrintController();
        doc.DefaultPageSettings.Margins=new Margins(8,8,8,8);
        doc.PrintPage+=(sender,e)=>{
          using(var f=new Font("Arial",10,FontStyle.Bold))using(var f2=new Font("Arial",8)){
            e.Graphics.DrawString("PRINTFLOW HD",f,Brushes.Black,5,5);
            e.Graphics.DrawString("Teste pelo Windows\nSem valor fiscal\n"+DateTime.Now.ToString("dd/MM HH:mm:ss"),f2,Brushes.Black,new RectangleF(5,28,240,70));
          }
          e.HasMorePages=false;
        };
        doc.Print();
      }
    }
    public static bool PrivateIP(IPAddress ip) {
      if(ip==null||ip.AddressFamily!=AddressFamily.InterNetwork)return false;
      byte[] b=ip.GetAddressBytes();
      return b[0]==10 || (b[0]==172&&b[1]>=16&&b[1]<=31) || (b[0]==192&&b[1]==168);
    }
    public static string[] LocalAddresses() {
      return NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up && n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
        .SelectMany(n=>n.GetIPProperties().UnicastAddresses).Select(a=>a.Address).Where(PrivateIP).Select(a=>a.ToString()).Distinct().ToArray();
    }
    public static async Task<TcpClient> Connect(string ip,int port) {
      var client=new TcpClient(AddressFamily.InterNetwork);
      try {var t=client.ConnectAsync(IPAddress.Parse(ip),port);if(await Task.WhenAny(t,Task.Delay(4000))!=t)throw new IOException("Servidor não respondeu em 4 segundos.");await t;return client;}
      catch {client.Close();throw;}
    }
  }

  sealed class Preferences {
    readonly Dictionary<string,string> values=new Dictionary<string,string>();
    readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PrintFlowHD","settings-v1.txt");
    public Preferences(string filePath=null){
      if(filePath!=null)path=filePath;
      try{if(File.Exists(path))foreach(var line in File.ReadAllLines(path,Encoding.UTF8)){
        int i=line.IndexOf('=');if(i>0)values[line.Substring(0,i)]=Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(i+1)));
      }}catch{values.Clear();}
    }
    public string Get(string key,string fallback=""){string v;return values.TryGetValue(key,out v)?v:fallback;}
    public int Port(string key){int v;return int.TryParse(Get(key),out v)&&v>=1024&&v<=65535?v:9100;}
    public void Set(string key,string value){if(key=="browserUrl"||key.StartsWith("smart",StringComparison.Ordinal)||!string.IsNullOrWhiteSpace(value))values[key]=value;}
    public void Save(){
      Directory.CreateDirectory(Path.GetDirectoryName(path));
      string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
      try{
        File.WriteAllLines(temp,values.Select(x=>x.Key+"="+Convert.ToBase64String(Encoding.UTF8.GetBytes(x.Value))),Encoding.UTF8);
        if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
      }finally{if(File.Exists(temp))File.Delete(temp);}
    }
  }

  // Create tabs in their final order via AddRange. Inserting a page into an
  // uncreated native TabControl caused the Intelligent page to disappear.
  sealed class MainTabs:TabControl {
    public readonly TabPage Server,Client,Smart,Diagnostic,Settings,Quality,Traffic,Updates;
    static TabPage Page(string text,Color background){return new TabPage(text){BackColor=background,AutoScroll=true};}
    public MainTabs(Color background){
      Dock=DockStyle.Fill;Padding=new Point(5,6);Multiline=true;Font=new Font("Segoe UI Semibold",10);
      Server=Page("SERVIDOR USB",background);Client=Page("CLIENTE DE REDE",background);
      Smart=Page("INTELIGENTE",background);Diagnostic=Page("DIAGNÓSTICO",background);
      Settings=Page("CONFIGURAÇÕES",background);Quality=Page("QUALIDADE",background);
      Traffic=Page("TRÁFEGO",background);Updates=Page("ATUALIZAÇÕES",background);
      TabPages.AddRange(new[]{Server,Client,Smart,Diagnostic,Settings,Quality,Traffic,Updates});
    }
  }

  class MainForm:Form {
    readonly Color ink=Color.FromArgb(20,34,50), muted=Color.FromArgb(88,107,125), blue=Color.FromArgb(27,92,205), light=Color.FromArgb(240,245,250);
    ComboBox printer,localIP,driver;
    NumericUpDown serverPort,clientPort;
    TextBox remoteIP,printerName,log;
    Label state,metrics,clientState,admin;
    Button start,stop,fw,localTest,install,connect,test,refreshServer,refreshDrivers;
    Relay relay; System.Windows.Forms.Timer timer;
    ComboBox diagQueue; ListBox diagJobs; Label diagStatus,diagConfig; Panel diagPanel;
    bool diagBusy;
    readonly Preferences prefs=new Preferences();
    bool saveWarning;
    readonly bool launchedAtLogon,resumeAfterUpdate;
    bool allowExit,closing,driversLoaded,autoPending,initialShown;
    bool restoringWindow, hidingWindow, restoreRequested, minimizeQueued;
    NotifyIcon tray;
    ToolStripMenuItem trayStart,trayStop;
    CheckBox launchServer;
    int autoGeneration;
    Label startupStatus;
    ComboBox browserChoice,qualityPrinter,qualityPaper,qualityRes,qualityOrientation;
    TextBox browserAddress;
    Label browserStatus,qualityStatus; CheckBox browserAuto;
    bool qualityBusy;
    Button qualityApply,qualityTest,qualityNative,qualityRestore;
    Label qualitySaved;
    QualitySnapshot currentQuality;


    readonly object logGate=new object();
    readonly Queue<string> logPending=new Queue<string>();
    int logOmitted;

    Label smartStatus,smartDiagnostic;
    ComboBox smartA4,smartThermal;
    TextBox smartA4Rules,smartThermalRules;
    CheckBox smartEnabled,smartStartup;
    readonly ChromeAssist chromeAssist=new ChromeAssist();
    readonly ChromeBridgeServer chromeBridge=new ChromeBridgeServer();
    System.Windows.Forms.Timer smartTimer;
    CancellationTokenSource smartCancel=new CancellationTokenSource();
    bool smartBusy,smartLoading;
    DateTime smartNext=DateTime.MinValue,smartCaptureUntil=DateTime.MinValue;
    Label trafficStatus,updateStatus;
    Button updateCheck,updateInstall,captureButton;
    ComboBox probeMode;
    CheckBox separateQueries,automaticUpdates;
    bool updateBusy;
    ReleaseInfo available;
    DateTime nextCheck=DateTime.UtcNow.AddSeconds(10);
    public MainForm(bool startup,bool resume) {
      launchedAtLogon=startup;resumeAfterUpdate=resume;
      Text="PrintFlow HD v"+Updater.VersionText+" | Impressão em rede"; Size=new Size(920,710); MinimumSize=new Size(920,710); StartPosition=FormStartPosition.CenterScreen;
      BackColor=light; Font=new Font("Segoe UI",10);
      try{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);}catch{}
      relay=new Relay(Log);
      var top=new Panel {Dock=DockStyle.Top,Height=93,BackColor=ink};
      var title=new Label{Text="PrintFlow HD",ForeColor=Color.White,Font=new Font("Segoe UI Semibold",25),Location=new Point(25,12),AutoSize=true};
      var sub=new Label{Text="Servidor USB  •  Clientes TCP/IP  •  Windows 11  •  v"+Updater.VersionText,ForeColor=Color.FromArgb(190,210,230),Location=new Point(28,59),AutoSize=true};
      admin=new Label{Text=WindowsTools.IsAdmin()?"Administrador":"Modo comum",ForeColor=Color.White,AutoSize=true,Anchor=AnchorStyles.Top|AnchorStyles.Right,Location=new Point(735,30)};
      top.Controls.AddRange(new Control[]{title,sub,admin});Controls.Add(top);
      var tabs=new MainTabs(light);
      var srv=tabs.Server;var cli=tabs.Client;var smart=tabs.Smart;var diag=tabs.Diagnostic;
      var settings=tabs.Settings;var quality=tabs.Quality;var traffic=tabs.Traffic;var updates=tabs.Updates;
      Controls.Add(tabs);tabs.BringToFront();
      BuildServer(srv);BuildClient(cli);BuildDiagnostic(diag);BuildSettings(settings);BuildQuality(quality);BuildTraffic(traffic);BuildUpdates(updates);BuildSmart(smart);
      if(!StartupPolicy.StartOnOpen(prefs,resume)&&!launchedAtLogon){
        try{RefreshServer();}catch(Exception e){state.Text="● IMPRESSORAS INDISPONÍVEIS — atualize a lista";state.ForeColor=Color.FromArgb(172,60,35);}
      }
      serverPort.Value=prefs.Port("serverPort");clientPort.Value=prefs.Port("clientPort");
      remoteIP.Text=prefs.Get("clientIP");printerName.Text=prefs.Get("clientPrinterName","PrintFlow HD - Bematech");
      localIP.SelectedIndexChanged+=(a,b)=>SavePreferences();
      printer.SelectedIndexChanged+=(a,b)=>SavePreferences();
      driver.SelectedIndexChanged+=(a,b)=>SavePreferences();
      serverPort.ValueChanged+=(a,b)=>SavePreferences();clientPort.ValueChanged+=(a,b)=>SavePreferences();
      printerName.Leave+=(a,b)=>SavePreferences();remoteIP.Leave+=(a,b)=>SavePreferences();
      tabs.SelectedIndexChanged+=(a,b)=>{if(tabs.SelectedTab==diag)RefreshDiagnostic();if(tabs.SelectedTab==quality)RefreshQualityPrinters();if(tabs.SelectedTab==smart)LoadSmartPrinters();};
      timer=new System.Windows.Forms.Timer{Interval=500};timer.Tick+=(s,e)=>UpdateMetrics();timer.Start();
      smartTimer=new System.Windows.Forms.Timer{Interval=250};smartTimer.Tick+=(s,e)=>TickSmart();
      SetupTray();
      if(launchedAtLogon||resumeAfterUpdate)WindowState=FormWindowState.Minimized;
      Resize+=(s,e)=>{
        if(initialShown&&!restoringWindow&&!hidingWindow&&Visible&&WindowState==FormWindowState.Minimized&&!minimizeQueued){
          minimizeQueued=true;BeginInvoke(new Action(()=>{
            minimizeQueued=false;
            if(!restoringWindow&&!hidingWindow&&WindowState==FormWindowState.Minimized)MinimizeTray();
          }));
        }
      };
      Shown+=(s,e)=>{
        initialShown=true;
        if(launchedAtLogon&&!restoreRequested)MinimizeTray();
        // Restore an interrupted previous session; policy is current-user only.
        try{
          if(SmartPolicy.WindowsMode(prefs)){WindowsRouting.Restore();WindowsRouting.Enable();}
          else WindowsRouting.Disable();
        }catch(Exception ex){smartStatus.Text="Modo Windows: "+ex.Message;}
        chromeBridge.Configure(SmartPolicy.Config(prefs),SmartPolicy.WindowsMode(prefs),smartCancel.Token);
        chromeBridge.Start();
        smartTimer.Start();
        if(StartupPolicy.StartOnOpen(prefs,resumeAfterUpdate)){
          if((launchedAtLogon||resumeAfterUpdate)&&!restoreRequested)MinimizeTray();
          StartAtLogon(resumeAfterUpdate);
          if(launchedAtLogon)OpenSavedBrowserAtLogon();
        }else LoadDriversOnce();
        // A regular shortcut opening of a configured server also starts it.
        // Startup registration is activated only on explicit server configuration.
        if(!launchedAtLogon&&!resumeAfterUpdate)LoadDriversOnce();
      };
      FormClosing+=(s,e)=>{
        if(e.CloseReason==CloseReason.UserClosing&&!allowExit){e.Cancel=true;MinimizeTray();return;}
        if(e.CloseReason==CloseReason.UserClosing){
          if(relay.Active>0&&MessageBox.Show("Existem trabalhos em andamento. Encerrar pode interromper a impressão. Continuar?","PrintFlow HD",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes){e.Cancel=true;allowExit=false;return;}
          if(relay.Running&&MessageBox.Show("Encerrar o servidor? Os clientes ficarão sem imprimir.","PrintFlow HD",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes){e.Cancel=true;allowExit=false;return;}
        }
        closing=true;CancelAutoStart();smartCancel.Cancel();smartTimer.Stop();chromeBridge.Dispose();
        try{WindowsRouting.Restore();}catch(Exception ex){Log("Restauração automática: "+ex.Message);}
        SavePreferences();relay.Stop();timer.Stop();
        if(tray!=null){tray.Visible=false;tray.Dispose();}
      };

    }
    Label LabelAt(Control p,string text,int x,int y,int size=10,bool bold=false) {var l=new Label{Text=text,Location=new Point(x,y),AutoSize=true,ForeColor=bold?ink:muted,Font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular)};p.Controls.Add(l);return l;}
    Button Btn(Control p,string text,int x,int y,int w,Action action,bool primary=false) {var b=new Button{Text=text,Location=new Point(x,y),Size=new Size(w,39),FlatStyle=FlatStyle.Flat,BackColor=primary?blue:Color.White,ForeColor=primary?Color.White:ink,Cursor=Cursors.Hand,Font=new Font("Segoe UI Semibold",10)};b.FlatAppearance.BorderColor=primary?blue:Color.FromArgb(200,214,225);b.Click+=(s,e)=>action();p.Controls.Add(b);return b;}
    ComboBox Combo(Control p,int x,int y,int w){var c=new ComboBox{Location=new Point(x,y),Width=w,DropDownStyle=ComboBoxStyle.DropDownList,Font=new Font("Segoe UI",11)};p.Controls.Add(c);return c;}
    TextBox Input(Control p,int x,int y,int w,string value){var t=new TextBox{Location=new Point(x,y),Width=w,Text=value,Font=new Font("Segoe UI",11)};p.Controls.Add(t);return t;}
    NumericUpDown Port(Control p,int x,int y){var n=new NumericUpDown{Location=new Point(x,y),Width=110,Minimum=1024,Maximum=65535,Value=9100,Font=new Font("Segoe UI",11)};p.Controls.Add(n);return n;}
    static string Selected(ComboBox c){return c.SelectedItem==null?"":c.SelectedItem.ToString();}
    void SetupTray(){
      var menu=new ContextMenuStrip();
      menu.Items.Add("Abrir PrintFlow HD",null,(s,e)=>RestoreWindow());
      trayStart=new ToolStripMenuItem("Iniciar servidor",null,(s,e)=>{RestoreWindow();StartServer();});
      trayStop=new ToolStripMenuItem("Parar servidor",null,(s,e)=>StopServer());
      menu.Items.Add(trayStart);menu.Items.Add(trayStop);
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add("Sair (encerra o servidor)",null,(s,e)=>{allowExit=true;Close();});
      tray=new NotifyIcon{Icon=Icon??SystemIcons.Application,Text="PrintFlow HD",Visible=true,ContextMenuStrip=menu};
      tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left)RestoreWindow();};
      tray.DoubleClick+=(s,e)=>RestoreWindow();
      UpdateTray();
    }
    void UpdateTray(){
      if(tray==null||closing)return;
      tray.Text=relay.Running?"PrintFlow HD — servidor online":autoPending?"PrintFlow HD — aguardando rede":"PrintFlow HD — servidor parado";
      trayStart.Enabled=!relay.Running&&!autoPending;trayStop.Enabled=relay.Running||autoPending;
    }
    void Notify(string title,string text,ToolTipIcon icon){
      if(tray!=null&&!closing){tray.ShowBalloonTip(5000,title,text,icon);}
    }
    protected override void WndProc(ref Message m){
      const int WM_SYSCOMMAND=0x0112,SC_MINIMIZE=0xF020;
      if(m.Msg==WM_SYSCOMMAND&&(m.WParam.ToInt64()&0xfff0)==SC_MINIMIZE&&initialShown&&!closing&&!restoringWindow){
        MinimizeTray();return;
      }
      base.WndProc(ref m);
    }
    void MinimizeTray(){
      if(closing||hidingWindow)return;
      hidingWindow=true;
      try{
        // Hidden windows disappear from the taskbar automatically. Never change
        // ShowInTaskbar: resetting it can recreate the native window handle.
        Hide();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        UpdateTray();
      }finally{hidingWindow=false;}
    }
    public void RestoreWindow(){
      if(closing||restoringWindow)return;
      restoreRequested=true;restoringWindow=true;
      try{
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(!Visible)Show();
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        PerformLayout();Activate();BringToFront();Invalidate(true);Update();
        LoadDriversOnce();
      }finally{restoringWindow=false;}
    }
    void LoadDriversOnce(){if(!driversLoaded){driversLoaded=true;LoadDrivers();}}
    void BuildSettings(Control p){
      LabelAt(p,"Inicialização automática do servidor",25,20,18,true);
      LabelAt(p,"Ative SOMENTE no computador conectado à impressora USB.",25,59);
      launchServer=new CheckBox{Text="Ligar o servidor automaticamente ao entrar no Windows (minimizado)",Location=new Point(25,102),Size=new Size(810,34),Font=new Font("Segoe UI Semibold",11),Checked=StartupPolicy.AutoEnabled(prefs)};
      p.Controls.Add(launchServer);
      LabelAt(p,"Clientes: só precisam do PrintFlow aberto se usarem o assistente inteligente do Chrome.",25,148,10);
      Btn(p,"Salvar inicialização",25,198,226,SaveStartup,true);
      Btn(p,"Minimizar agora",263,198,190,MinimizeTray);
      startupStatus=new Label{Text="",Location=new Point(25,254),Size=new Size(810,70),ForeColor=ink,Font=new Font("Segoe UI Semibold",10)};p.Controls.Add(startupStatus);
      LabelAt(p,"O X minimiza. Clique no ícone para abrir; use Sair para encerrar.",25,322,10);
      BuildBrowserSettings(p);RefreshStartupStatus();
    }
    void RefreshStartupStatus(){
      try{
        if(StartupPolicy.AutoEnabled(prefs)){
          startupStatus.Text=StartupRegistration.Enabled()?"Servidor automático registrado para este usuário. O servidor inicia ao entrar no Windows.":"Servidor automático configurado, mas o registro do Windows não está correto. Clique Salvar inicialização.";
        }else startupStatus.Text=SmartPolicy.RunAtLogon(prefs)?"Somente o assistente inteligente inicia com o Windows; servidor desligado.":"Inicialização automática do servidor desligada. Nos clientes, deixe assim.";
      }catch(Exception e){startupStatus.Text="Não foi possível verificar a inicialização: "+e.Message;}
    }
    void BuildBrowserSettings(Control p){
      LabelAt(p,"Navegador do sistema de vendas / Pix",25,367,16,true);
      LabelAt(p,"Navegador escolhido",25,407,10,true);browserChoice=Combo(p,25,430,320);
      browserChoice.Items.AddRange(BrowserTools.Names);int index=Array.IndexOf(BrowserTools.Names,prefs.Get("browser","Microsoft Edge"));browserChoice.SelectedIndex=index<0?0:index;
      LabelAt(p,"Endereço do sistema (URL)",25,469,10,true);browserAddress=Input(p,25,493,790,prefs.Get("browserUrl"));
      browserAuto=new CheckBox{Text="Abrir este endereço automaticamente ao entrar no Windows (se inicialização ativa)",Location=new Point(25,533),Size=new Size(790,32),Font=new Font("Segoe UI",10),Checked=prefs.Get("browserAuto")=="1"};p.Controls.Add(browserAuto);
      Btn(p,"Salvar navegador",25,578,210,SaveBrowser,true);
      Btn(p,"Abrir sistema agora",249,578,220,OpenBrowser);
      browserStatus=new Label{Text="Usa o navegador escolhido e seus perfis existentes; não altera configurações do navegador.",Location=new Point(25,634),Size=new Size(790,48),ForeColor=muted,Font=new Font("Segoe UI",10)};p.Controls.Add(browserStatus);
      ((TabPage)p).AutoScrollMinSize=new Size(0,696);
    }
    void SaveBrowser(){
      try{
        string address=browserAddress.Text.Trim();
        if(browserAuto.Checked||address!="")address=BrowserTools.Validate(address);
        prefs.Set("browser",Selected(browserChoice));prefs.Set("browserUrl",address);
        prefs.Set("browserAuto",browserAuto.Checked?"1":"0");SavePreferences(true);
        browserStatus.Text="Navegador e endereço salvos.";
      }catch(Exception e){browserStatus.Text="Falha: "+e.Message;Error(e);}
    }
    void OpenBrowser(){
      try{BrowserTools.Open(Selected(browserChoice),browserAddress.Text);browserStatus.Text="Solicitação de abertura enviada ao navegador.";}
      catch(Exception e){browserStatus.Text="Falha: "+e.Message;Error(e);}
    }
    void OpenSavedBrowserAtLogon(){
      if(prefs.Get("browserAuto")!="1")return;
      try{BrowserTools.Open(prefs.Get("browser","Microsoft Edge"),prefs.Get("browserUrl"));}
      catch(Exception e){Notify("Navegador não aberto",e.Message,ToolTipIcon.Warning);}
    }
    void BuildTraffic(Control p){
      LabelAt(p,"Análise das requisições",25,20,18,true);
      LabelAt(p,"Distingue consultas documentadas de fluxos de impressão. Não altera dados desconhecidos.",25,57,10);
      trafficStatus=new Label{Location=new Point(25,100),Size=new Size(810,64),Font=new Font("Segoe UI Semibold",12),ForeColor=ink};p.Controls.Add(trafficStatus);
      LabelAt(p,"Modo da impressora",25,179,10,true);probeMode=Combo(p,25,203,310);
      probeMode.Items.AddRange(new[]{"Automático","ESC/POS","ESC/Bema"});probeMode.SelectedIndex=0;
      separateQueries=new CheckBox{Text="Separar consultas de estado reconhecidas (modo experimental)",Location=new Point(25,249),Size=new Size(810,28),Enabled=false};p.Controls.Add(separateQueries);
      probeMode.SelectedIndexChanged+=(a,b)=>{separateQueries.Checked=false;relay.ProbeMode=Selected(probeMode);separateQueries.Enabled=probeMode.SelectedIndex>0;};
      separateQueries.CheckedChanged+=(a,b)=>{
        if(separateQueries.Checked&&MessageBox.Show("Somente consultas completas reconhecidas serão separadas. Ainda não há resposta USB bidirecional confirmada; o cliente pode continuar consultando. Usar só para teste?", "Separar consultas",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes){separateQueries.Checked=false;return;}
        relay.SeparateQueries=separateQueries.Checked;
      };
      LabelAt(p,"Diagnóstico local de fluxos curtos",25,303,14,true);
      captureButton=Btn(p,"Capturar por 60 segundos",25,345,262,()=>{
        if(MessageBox.Show("Exibir em hexadecimal os fluxos de até 16 bytes no histórico local por 60 segundos? Isso pode expor pequenos fragmentos de dados. Não compartilhe comprovantes ou dados pessoais.", "Captura controlada",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        relay.CaptureShort();captureButton.Enabled=false;
      },true);
      Btn(p,"Copiar histórico local",305,345,224,()=>{FlushLog();if(log.TextLength>0)Clipboard.SetText(log.Text);});
      var info=new Label{Text="Faça uma impressão única durante a captura. Consulte o histórico do servidor. O modo padrão só monitora. A separação é opcional e reinicia desativada. Não simulamos respostas de papel, tampa ou estado físico.",Location=new Point(25,405),Size=new Size(805,78),ForeColor=muted};p.Controls.Add(info);
    }
    void BuildUpdates(Control p){
      LabelAt(p,"Atualizações do PrintFlow HD",25,20,18,true);
      LabelAt(p,"Versão instalada: "+Updater.VersionText,25,62,12,true);
      automaticUpdates=new CheckBox{Text="Verificar novas versões automaticamente (a cada 6 horas)",Location=new Point(25,106),Size=new Size(810,34),Checked=prefs.Get("autoUpdate","1")=="1"};p.Controls.Add(automaticUpdates);
      automaticUpdates.CheckedChanged+=(s,e)=>{prefs.Set("autoUpdate",automaticUpdates.Checked?"1":"0");SavePreferences();nextCheck=DateTime.UtcNow;};
      updateCheck=Btn(p,"Verificar atualização",25,165,235,()=>CheckUpdates(true),true);
      updateInstall=Btn(p,"Baixar e instalar",275,165,225,InstallUpdate);updateInstall.Enabled=false;
      Btn(p,"Abrir versões no GitHub",514,165,250,()=>Process.Start("https://github.com/"+Updater.Repository+"/releases"));
      updateStatus=new Label{Text="Aguardando verificação.",Location=new Point(25,225),Size=new Size(810,105),ForeColor=ink,Font=new Font("Segoe UI Semibold",11)};p.Controls.Add(updateStatus);
      var details=new Label{Text="O aplicativo verifica a versão no seu repositório público e confere o SHA-256 publicado pelo GitHub. Só instala após confirmação, sem interromper uma transferência ativa. As configurações e a fila do Windows são preservadas.",Location=new Point(25,344),Size=new Size(805,85),ForeColor=muted};p.Controls.Add(details);
    }
    async void CheckUpdates(bool manual){
      if(updateBusy||closing)return;
      updateBusy=true;nextCheck=DateTime.UtcNow.AddHours(6);updateCheck.Enabled=updateInstall.Enabled=false;
      updateStatus.Text="Consultando a versão oficial no GitHub...";
      try{
        var release=await Task.Run(()=>Updater.Check());
        if(closing)return;
        available=release;
        updateStatus.Text=release==null?"O PrintFlow HD está atualizado.":"Nova versão disponível: "+release.Version+" — "+(release.Bytes/1024)+" KB. Clique em Baixar e instalar.";
        if(release!=null&&!manual)Notify("Atualização disponível","PrintFlow HD "+release.Version+" — abra a aba Atualizações.",ToolTipIcon.Info);
      }catch(Exception e){available=null;updateStatus.Text="Não foi possível verificar: "+e.Message;}
      finally{if(!closing){updateBusy=false;updateCheck.Enabled=true;updateInstall.Enabled=available!=null;}}
    }
    async void InstallUpdate(){
      if(updateBusy||available==null||closing)return;
      if(WindowsTools.IsAdmin()){MessageBox.Show("Para atualizar, saia pelo ícone e abra a versão instalada em modo comum, sem Executar como administrador.","Atualização");return;}
      var release=available;updateBusy=true;updateCheck.Enabled=updateInstall.Enabled=false;
      try{
        updateStatus.Text="Baixando instalador e verificando SHA-256...";
        string path=await Task.Run(()=>Updater.Download(release));if(closing)return;
        updateStatus.Text="Instalador verificado. Confirme a instalação.";
        bool wasRunning=relay.Running||autoPending;
        if(MessageBox.Show("Instalar a versão "+release.Version+" agora? Se o servidor estiver ativo, haverá uma breve interrupção. Confira se não há vendas aguardando impressão.", "Atualizar PrintFlow HD",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes){try{File.Delete(path);}catch{}return;}
        Updater.Verify(path,release);
        SavePreferences(true);
        if(!relay.TryStopIdle()){try{File.Delete(path);}catch{}throw new IOException("Há impressões em transferência. Aguarde o contador Ativos chegar a zero e tente novamente.");}
        CancelAutoStart();
        Updater.PendingPath=path;Updater.PendingArguments="/SILENT /NORESTART /UPDATE=1 /RESUME="+(wasRunning?"1":"0");
        allowExit=true;Close();
      }catch(Exception e){updateStatus.Text="Não foi possível instalar: "+e.Message;Error(e);}
      finally{if(!closing){updateBusy=false;updateCheck.Enabled=true;updateInstall.Enabled=available!=null;}}
    }
    void BuildSmart(Control p){
      LabelAt(p,"Impressão inteligente — Google Chrome",25,14,18,true);
      LabelAt(p,"A extensão do Chrome reconhece o PDF e avisa o PrintFlow antes de imprimir.",25,49,10);
      LabelAt(p,"DANFE / A4",25,92,10,true);smartA4=Combo(p,25,115,395);
      LabelAt(p,"Cupom / Pix (térmica)",440,92,10,true);smartThermal=Combo(p,440,115,395);
      Btn(p,"Atualizar impressoras",25,154,225,LoadSmartPrinters);
      LabelAt(p,"Palavras do título — A4 (separe por ;)",25,207,10,true);smartA4Rules=Input(p,25,230,805,prefs.Get("smartA4Rules",SmartRules.DefaultA4));smartA4Rules.MaxLength=1000;
      LabelAt(p,"Palavras do título — térmica (separe por ;)",25,271,10,true);smartThermalRules=Input(p,25,294,805,prefs.Get("smartThermalRules",SmartRules.DefaultThermal));smartThermalRules.MaxLength=1000;
      smartEnabled=new CheckBox{Text="Ativar seleção automática pela impressora padrão do Windows",Location=new Point(25,331),Size=new Size(805,28),Checked=SmartPolicy.Enabled(prefs)};p.Controls.Add(smartEnabled);
      smartStartup=new CheckBox{Text="Iniciar somente o assistente com o Windows (opcional no cliente)",Location=new Point(25,363),Size=new Size(805,28),Checked=SmartPolicy.RunAtLogon(prefs)};p.Controls.Add(smartStartup);
      smartStartup.Enabled=smartEnabled.Checked;
      smartEnabled.CheckedChanged+=(s,e)=>{smartStartup.Enabled=smartEnabled.Checked;if(!smartEnabled.Checked)smartStartup.Checked=false;};
      Btn(p,"Salvar configuração",25,408,225,SaveSmart,true);
      Btn(p,"Instalar extensão Chrome",265,408,245,OpenChromeExtension);
      Btn(p,"Diagnosticar prévia (30 s)",525,408,245,()=>{
        smartCaptureUntil=DateTime.UtcNow.AddSeconds(30);smartNext=DateTime.MinValue;
        smartDiagnostic.Text="Abra a prévia do Chrome em até 30 segundos. Mostra o tipo fiscal e os controles, sem mostrar URL ou chave.";
        smartStatus.Text="Modo diagnóstico: nenhuma seleção será alterada.";
      });
      LabelAt(p,"Instale a extensão uma vez. O PrintFlow não confirma a impressão.",25,457,10,true);
      smartStatus=new Label{Text="Assistente desativado. Selecione as filas e salve.",Location=new Point(25,491),Size=new Size(805,72),ForeColor=ink,Font=new Font("Segoe UI Semibold",10)};p.Controls.Add(smartStatus);
      smartDiagnostic=new Label{Text="Sem diagnóstico. Não registra URL, chave fiscal ou conteúdo da nota.",Location=new Point(25,566),Size=new Size(805,80),ForeColor=muted,Font=new Font("Segoe UI",10)};p.Controls.Add(smartDiagnostic);
      LabelAt(p,"A extensão precisa estar conectada e reconhecer o documento antes de abrir a prévia.",25,650,9);
      ((TabPage)p).AutoScrollMinSize=new Size(0,690);
      if(SmartPolicy.WindowsMode(prefs))smartStatus.Text="Modo Windows ativo. Aguardando extensão do Chrome.";
      else if(SmartPolicy.Enabled(prefs))smartStatus.Text="Novo modo automático: salve a configuração para autorizar o uso da impressora padrão do Windows.";
    }
    void OpenChromeExtension(){
      try{
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ChromeExtension");
        if(!File.Exists(Path.Combine(path,"manifest.json")))throw new IOException("Instale o PrintFlow HD com o instalador oficial.");
        Clipboard.SetText(path);
        BrowserTools.OpenChromeExtensions();
        MessageBox.Show("1. Na página de extensões do Chrome, ative o Modo do desenvolvedor.\r\n2. Clique em Carregar sem compactação.\r\n3. Cole o caminho da pasta (já copiado) e confirme.\r\n\r\n"+path+"\r\n\r\nFaça isso uma única vez. Depois deixe o PrintFlow em segundo plano.","Instalar extensão",MessageBoxButtons.OK,MessageBoxIcon.Information);
      }catch(Exception e){Error(e);}
    }
    async void LoadSmartPrinters(){
      if(smartLoading)return;smartLoading=true;
      try{
        string oldA4=Selected(smartA4),oldThermal=Selected(smartThermal);
        if(oldA4=="")oldA4=prefs.Get("smartA4");if(oldThermal=="")oldThermal=prefs.Get("smartThermal");
        var list=await Task.Run(()=>PrinterSettings.InstalledPrinters.Cast<string>().ToArray());
        if(closing)return;
        smartA4.Items.Clear();smartThermal.Items.Clear();smartA4.Items.AddRange(list);smartThermal.Items.AddRange(list);
        if(oldA4!=""){smartA4.SelectedItem=oldA4;}
        else{
          var a=list.Where(x=>x.IndexOf("L3150",StringComparison.OrdinalIgnoreCase)>=0).ToArray();
          if(a.Length==1)smartA4.SelectedItem=a[0];
        }
        if(oldThermal!=""){smartThermal.SelectedItem=oldThermal;}
        else{
          var t=list.Where(x=>x.StartsWith("PrintFlow",StringComparison.OrdinalIgnoreCase)).ToArray();
          if(t.Length==1)smartThermal.SelectedItem=t[0];
          else if(t.Length==0){var physical=list.Where(x=>x.IndexOf("4200",StringComparison.OrdinalIgnoreCase)>=0).ToArray();if(physical.Length==1)smartThermal.SelectedItem=physical[0];}
        }
      }catch(Exception e){smartStatus.Text="Não foi possível listar impressoras: "+e.Message;}
      finally{smartLoading=false;}
    }
    void SaveSmart(){
      try{
        string a=Selected(smartA4),t=Selected(smartThermal);
        if(smartEnabled.Checked&&(a==""||t==""||string.Equals(a,t,StringComparison.OrdinalIgnoreCase)))throw new IOException("Escolha duas filas diferentes: A4 e térmica.");
        if(smartEnabled.Checked&&(smartA4Rules.Text.Trim()==""||smartThermalRules.Text.Trim()==""))throw new IOException("Informe palavras de identificação para as duas categorias.");
        if(smartEnabled.Checked&&!SmartPolicy.WindowsMode(prefs)){
          if(MessageBox.Show("O PrintFlow vai configurar o Chrome para usar a impressora padrão do Windows e alterná-la ao reconhecer um documento. Outros aplicativos podem usar esse padrão temporariamente. Fora do Chrome, tenta restaurar a impressora anterior. Se o Windows pedir, autorize uma vez como administrador. Ativar?",
            "Impressão automática",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        }
        smartCancel.Cancel();smartCancel=new CancellationTokenSource();smartCaptureUntil=DateTime.MinValue;
        if(smartEnabled.Checked){WindowsRouting.Enable(true);}
        else {WindowsRouting.Disable(true);}
        prefs.Set("smartWindowsConsent",smartEnabled.Checked?"1":"0");
        prefs.Set("smartA4",a);prefs.Set("smartThermal",t);
        prefs.Set("smartA4Rules",smartA4Rules.Text.Trim());prefs.Set("smartThermalRules",smartThermalRules.Text.Trim());
        prefs.Set("smartEnabled",smartEnabled.Checked?"1":"0");prefs.Set("smartStartup",smartEnabled.Checked&&smartStartup.Checked?"1":"0");
        SavePreferences(true);
        chromeBridge.Configure(SmartPolicy.Config(prefs),SmartPolicy.WindowsMode(prefs),smartCancel.Token);
        StartupRegistration.Set(StartupPolicy.AutoEnabled(prefs)||SmartPolicy.RunAtLogon(prefs));
        RefreshStartupStatus();smartNext=DateTime.MinValue;
        smartStatus.Text=SmartPolicy.WindowsMode(prefs)?"Modo Windows ativado. Instale a extensão Chrome uma vez e reinicie o Chrome para carregar a política.":"Assistente desativado. Configurações anteriores restauradas.";
      }catch(Exception e){smartStatus.Text="Falha ao salvar: "+e.Message;Error(e);}
    }
    async void TickSmart(){
      if(closing||smartBusy||DateTime.UtcNow<smartNext)return;
      bool capture=DateTime.UtcNow<smartCaptureUntil;
      if(!SmartPolicy.WindowsMode(prefs)&&!capture)return;
      smartNext=DateTime.UtcNow.AddMilliseconds(capture?750:600);smartBusy=true;
      var config=SmartPolicy.Config(prefs);var token=smartCancel.Token;
      try{
        if(capture){
          var result=await Task.Run(()=>chromeAssist.Diagnose(config,token));
          if(closing||token.IsCancellationRequested)return;
          if(result.Chrome)smartDiagnostic.Text=(result.Details??"Controles não acessíveis.")+"\r\nDestino: "+(string.IsNullOrWhiteSpace(result.Printer)?"não identificado":result.Printer);
          if(result.Preview){smartCaptureUntil=DateTime.MinValue;smartStatus.Text=result.Status;smartNext=DateTime.UtcNow.AddSeconds(5);}
          else smartStatus.Text=result.Status;
        }else{
          await Task.Run(()=>chromeBridge.Maintain(token));
          if(closing||token.IsCancellationRequested)return;
          var view=chromeBridge.Snapshot;
          smartStatus.Text=DateTime.UtcNow-view.Contact>TimeSpan.FromSeconds(12)?"Aguardando a extensão do Chrome. Clique em Instalar extensão Chrome.":view.Status;
          if(!string.IsNullOrWhiteSpace(view.Details))smartDiagnostic.Text=view.Details;
        }
      }catch(Exception e){if(!closing)smartStatus.Text="Modo Windows: "+e.Message;}
      finally{smartBusy=false;}
    }
    void BuildQuality(Control p){
      LabelAt(p,"Qualidade e preferências de impressão",25,20,18,true);
      LabelAt(p,"Selecione a fila que usa para imprimir no Windows ou Edge.",25,57);
      LabelAt(p,"Impressora",25,99,10,true);qualityPrinter=Combo(p,25,123,620);
      Btn(p,"Atualizar",659,116,155,RefreshQualityPrinters);
      LabelAt(p,"Papel disponível no driver",25,176,10,true);qualityPaper=Combo(p,25,200,620);
      LabelAt(p,"Resolução / qualidade",25,251,10,true);qualityRes=Combo(p,25,275,300);
      LabelAt(p,"Orientação",350,251,10,true);qualityOrientation=Combo(p,350,275,295);qualityOrientation.Items.AddRange(new[]{"Retrato","Paisagem"});
      qualityApply=Btn(p,"Salvar e aplicar qualidade",25,340,255,ApplyQuality,true);
      qualityTest=Btn(p,"Teste de qualidade",293,340,190,TestQuality);
      qualityNative=Btn(p,"Preferências do driver",496,340,230,OpenQualityNative);
      qualityStatus=new Label{Text="Carregue a impressora.",Location=new Point(25,392),Size=new Size(795,64),ForeColor=ink,Font=new Font("Segoe UI Semibold",10)};p.Controls.Add(qualityStatus);
      qualitySaved=new Label{Text="Perfil local: nenhum.",Location=new Point(25,460),Size=new Size(795,50),ForeColor=muted,Font=new Font("Segoe UI",10)};p.Controls.Add(qualitySaved);
      qualityRestore=Btn(p,"Reaplicar perfil salvo",25,514,222,RestoreQuality);
      LabelAt(p,"Densidade, corte e opções privadas: use Preferências do driver.",25,566);
      LabelAt(p,"O Edge pode manter opções próprias. Ajuste a fila usada no PC cliente; RAW não é re-renderizado no servidor.",25,596,9);
      qualityPrinter.SelectedIndexChanged+=(a,b)=>{if(!qualityBusy)LoadQuality();};
      ((TabPage)p).AutoScrollMinSize=new Size(0,640);
      QualityBusy(false);
    }
    void QualityBusy(bool busy){
      qualityBusy=busy;qualityPrinter.Enabled=!busy;qualityPaper.Enabled=!busy;qualityRes.Enabled=!busy;qualityOrientation.Enabled=!busy;
      bool ok=!busy&&qualityPaper.SelectedItem!=null&&qualityRes.SelectedItem!=null&&qualityOrientation.SelectedIndex>=0;
      qualityApply.Enabled=qualityTest.Enabled=ok;qualityNative.Enabled=!busy&&qualityPrinter.SelectedItem!=null;
      qualityRestore.Enabled=!busy&&currentQuality!=null&&QualityProfile.Parse(prefs.Get(QualityProfile.Key(currentQuality.Printer)))!=null;
    }
    async void RefreshQualityPrinters(){
      if(qualityBusy)return;QualityBusy(true);
      try{
        string prior=Selected(qualityPrinter);if(prior=="")prior=prefs.Get("qualityPrinter");
        currentQuality=null;qualitySaved.Text="Perfil local: consultando...";
        var list=await Task.Run(()=>PrinterSettings.InstalledPrinters.Cast<string>().ToArray());
        qualityPrinter.Items.Clear();qualityPrinter.Items.AddRange(list);
        int index=Array.IndexOf(list,prior);
        if(index<0)index=Array.FindIndex(list,n=>n.StartsWith("PrintFlow",StringComparison.OrdinalIgnoreCase));
        if(index<0)index=Array.IndexOf(list,Selected(printer));if(index<0&&list.Length==1)index=0;
        if(index>=0){qualityPrinter.SelectedIndex=index;await LoadQualityDetail(list[index]);}
        else{qualityPaper.Items.Clear();qualityRes.Items.Clear();qualityStatus.Text="Selecione a impressora.";qualitySaved.Text="Perfil local: selecione a impressora.";}
      }catch(Exception e){qualityStatus.Text="Falha: "+e.Message;}finally{QualityBusy(false);}
    }
    async Task LoadQualityDetail(string name){
      currentQuality=null;qualitySaved.Text="Perfil local: consultando...";qualityPaper.Items.Clear();qualityRes.Items.Clear();qualityOrientation.SelectedIndex=-1;
      var data=await Task.Run(()=>QualityTools.Load(name));
      currentQuality=data;qualityPaper.Items.AddRange(data.Papers);qualityRes.Items.AddRange(data.Resolutions);qualityPaper.SelectedIndex=data.PaperIndex;qualityRes.SelectedIndex=data.ResolutionIndex;
      qualityOrientation.SelectedIndex=data.Landscape?1:0;
      prefs.Set("qualityPrinter",name);SavePreferences();
      qualityStatus.Text="Padrão atual do Windows: "+data.Papers[data.PaperIndex]+" | "+data.Resolutions[data.ResolutionIndex]+" | "+(data.Landscape?"Paisagem":"Retrato");
      var saved=QualityProfile.Parse(prefs.Get(QualityProfile.Key(name)));
      qualitySaved.Text=saved==null?"Perfil local: nenhum. Clique Salvar e aplicar qualidade.":saved.Matches(data)?"Perfil salvo e confirmado no Windows.":"Perfil salvo no PrintFlow, mas o padrão atual do Windows está diferente. Use Reaplicar perfil salvo.";
    }
    async void LoadQuality(){
      if(qualityBusy||Selected(qualityPrinter)=="")return;QualityBusy(true);
      try{await LoadQualityDetail(Selected(qualityPrinter));}
      catch(Exception e){qualityStatus.Text="Falha ao consultar o driver: "+e.Message;}finally{QualityBusy(false);}
    }
    async Task SaveAndApplyQuality(string name,PaperSize paper,PrinterResolution res,bool landscape){
      var wanted=QualityProfile.From(paper,res,landscape);
      try{
        QualityBusy(true);
        // Save the desired settings first, without claiming the driver accepted them.
        prefs.Set(QualityProfile.Key(name),wanted.Serialize());SavePreferences(true);
        await Task.Run(()=>QualityTools.Apply(name,paper,res,landscape));await LoadQualityDetail(name);
        if(wanted.Matches(currentQuality))qualityStatus.Text="Salvo e confirmado no Windows: "+qualityPaper.SelectedItem+" | "+qualityRes.SelectedItem+" | "+qualityOrientation.SelectedItem;
        else qualityStatus.Text="Perfil local salvo. O driver devolveu valores diferentes: "+qualityPaper.SelectedItem+" | "+qualityRes.SelectedItem+" | "+qualityOrientation.SelectedItem;
      }catch(Exception e){
        qualityStatus.Text="Não foi possível confirmar as opções no Windows: "+e.Message;
        qualitySaved.Text="Confira o perfil local e as Preferências do driver. O Windows pode rejeitar uma combinação.";
        Error(e);
      }finally{QualityBusy(false);}
    }
    async void ApplyQuality(){
      if(qualityBusy)return;
      try{
        string name=Selected(qualityPrinter);var paper=(PaperChoice)qualityPaper.SelectedItem;var res=(ResolutionChoice)qualityRes.SelectedItem;bool landscape=qualityOrientation.SelectedIndex==1;
        if(paper==null||res==null)throw new IOException("Selecione papel e resolução.");
        if(MessageBox.Show("Salvar o perfil desta impressora e aplicar ao padrão do usuário atual do Windows? O Edge pode sobrescrever opções por documento.","Qualidade",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        await SaveAndApplyQuality(name,paper.Value,res.Value,landscape);
      }catch(Exception e){Error(e);}
    }
    async void RestoreQuality(){
      if(qualityBusy||currentQuality==null)return;
      var data=currentQuality;var saved=QualityProfile.Parse(prefs.Get(QualityProfile.Key(data.Printer)));if(saved==null)return;
      var paper=data.Papers.FirstOrDefault(p=>saved.PaperMatches(p.Value));
      var res=data.Resolutions.FirstOrDefault(r=>saved.ResolutionMatches(r.Value));
      if(paper==null||res==null){MessageBox.Show("O perfil salvo não está disponível no driver atual. Selecione opções compatíveis.","Qualidade",MessageBoxButtons.OK,MessageBoxIcon.Warning);return;}
      if(MessageBox.Show("Reaplicar o perfil salvo de "+data.Printer+" ao Windows?","Qualidade",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
      await SaveAndApplyQuality(data.Printer,paper.Value,res.Value,saved.Landscape);
    }
    async void TestQuality(){
      if(qualityBusy)return;
      try{
        string name=Selected(qualityPrinter);var paper=(PaperChoice)qualityPaper.SelectedItem;var res=(ResolutionChoice)qualityRes.SelectedItem;
        if(paper==null||res==null)throw new IOException("Selecione papel e resolução.");
        bool landscape=qualityOrientation.SelectedIndex==1;
        if(MessageBox.Show("Enviar uma única página de teste para '"+name+"'? Confira a fila e não reenvie se não sair papel.","Teste de qualidade",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        QualityBusy(true);await Task.Run(()=>QualityTools.Test(name,paper.Value,res.Value,landscape));qualityStatus.Text="Teste enviado ao Windows. Confira a impressão no papel.";
      }catch(Exception e){qualityStatus.Text="Falha: "+e.Message;Error(e);}finally{QualityBusy(false);}
    }
    async void OpenQualityNative(){
      if(qualityBusy)return;
      string name=Selected(qualityPrinter);
      try{
        QualityBusy(true);
        // Native modal property sheet needs its parent window's UI thread.
        if(!QualityTools.PreferencesDialog(name,Handle)){qualityStatus.Text="Preferências canceladas.";return;}
        await LoadQualityDetail(name);
        var data=currentQuality;
        var saved=QualityProfile.From(data.Papers[data.PaperIndex].Value,data.Resolutions[data.ResolutionIndex].Value,data.Landscape);
        prefs.Set(QualityProfile.Key(name),saved.Serialize());SavePreferences(true);
        qualitySaved.Text="Perfil local atualizado com os valores lidos do Windows; as opções privadas pertencem ao driver.";
        qualityStatus.Text="Preferências do driver salvas no Windows: "+qualityPaper.SelectedItem+" | "+qualityRes.SelectedItem+" | "+qualityOrientation.SelectedItem;
      }catch(Exception e){qualityStatus.Text="Falha ao salvar preferências: "+e.Message;Error(e);}finally{QualityBusy(false);}
    }
    void CancelAutoStart(){autoPending=false;autoGeneration++;}
    void LockServerControls(bool locked){
      start.Enabled=!locked;stop.Enabled=locked;
      printer.Enabled=localIP.Enabled=serverPort.Enabled=refreshServer.Enabled=!locked;
    }
    void SaveStartup(){
      try{
        bool enabled=launchServer.Checked;
        if(enabled){
          if(!relay.Running&&!autoPending)ValidateServer();
          if(!StartupPolicy.IsServer(prefs)&&MessageBox.Show("A impressora física está ligada por USB a ESTE computador? Ative somente no servidor, nunca nos clientes.","Configurar servidor",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes){
            launchServer.Checked=false;return;
          }
          prefs.Set("serverRole","1");
        }
        prefs.Set("serverAutoChoice",enabled?"1":"0");
        prefs.Set("autoServer",enabled?"1":"0");
        SavePreferences(true);StartupRegistration.Set(enabled||SmartPolicy.RunAtLogon(prefs));RefreshStartupStatus();
        if(enabled&&!relay.Running&&!autoPending)StartAtLogon();
        if(!enabled&&autoPending){CancelAutoStart();LockServerControls(false);state.Text="● PARADO";state.ForeColor=ink;UpdateTray();}
      }catch(Exception e){startupStatus.Text="Falha ao configurar inicialização: "+e.Message;Error(e);}
    }
    async void StartAtLogon(bool force=false){
      if(!StartupPolicy.StartOnOpen(prefs,force)||relay.Running||autoPending||closing)return;
      string desiredIP=prefs.Get("serverIP"),desiredPrinter=prefs.Get("serverPrinter");int desiredPort=prefs.Port("serverPort");
      if(desiredIP==""||desiredPrinter==""||desiredPrinter.StartsWith("PrintFlow",StringComparison.OrdinalIgnoreCase)){
        state.Text="● PARADO — configure a impressora e o IP";
        Log("Inicialização automática: configuração do servidor incompleta.");
        try{RefreshServer();}catch{}
        Notify("Servidor não iniciado","Configure e salve a impressora física e o IP local.",ToolTipIcon.Warning);return;
      }
      int generation=++autoGeneration;autoPending=true;LockServerControls(true);UpdateTray();
      state.Text="● AGUARDANDO REDE E IMPRESSORA";state.ForeColor=ink;
      Log("Inicialização automática: esperando o IP "+desiredIP+" e a fila "+desiredPrinter+".");
      int attempt=0;string lastError="";
      while(autoPending&&!closing&&generation==autoGeneration){
        try{
          // Enumerate off the UI thread; the spooler or network may start late.
          var ready=await Task.Run(()=>new {IPs=WindowsTools.LocalAddresses(),Printers=PrinterSettings.InstalledPrinters.Cast<string>().ToArray()});
          if(!autoPending||closing||generation!=autoGeneration)return;
          if(!ready.IPs.Contains(desiredIP))throw new IOException("IP salvo ainda não está disponível: "+desiredIP);
          if(!ready.Printers.Contains(desiredPrinter))throw new IOException("Impressora salva ainda não está disponível: "+desiredPrinter);
          // Use this readiness snapshot directly, without refreshing or substituting defaults.
          printer.Items.Clear();printer.Items.AddRange(ready.Printers);
          localIP.Items.Clear();localIP.Items.AddRange(ready.IPs);
          printer.SelectedItem=desiredPrinter;localIP.SelectedItem=desiredIP;serverPort.Value=desiredPort;
          BeginRelay();
          autoPending=false;
          prefs.Set("serverRole","1");
          if(force&&StartupPolicy.EnableOnStart(prefs)){
            prefs.Set("autoServer","1");prefs.Set("serverAutoChoice","1");
            try{SavePreferences(true);StartupRegistration.Set(true);}catch(Exception e){Log("Registro de inicialização: "+e.Message);}
          }
          launchServer.Checked=StartupPolicy.AutoEnabled(prefs);
          RefreshStartupStatus();SavePreferences();UpdateTray();
          Notify("Servidor online",desiredIP+":"+desiredPort+" — "+desiredPrinter,ToolTipIcon.Info);return;
        }catch(Exception e){
          if(!autoPending||closing||generation!=autoGeneration)return;
          attempt++;
          state.Text="● AGUARDANDO REDE E IMPRESSORA";state.ForeColor=ink;
          if(lastError!=e.Message||attempt==1||attempt%6==0){lastError=e.Message;Log("Início automático: "+lastError+" — tentando novamente.");}
        }
        await Task.Delay(attempt<12?5000:15000);
      }
    }
    void BuildServer(Control p) {
      LabelAt(p,"Computador servidor",25,20,18,true);LabelAt(p,"Somente no PC com USB: iniciar registra o servidor para o próximo logon.",25,57);
      LabelAt(p,"Impressora física",25,99,10,true);printer=Combo(p,25,121,530);
      refreshServer=Btn(p,"Atualizar lista",570,115,160,RefreshServer);
      LabelAt(p,"Endereço IP local",25,170,10,true);localIP=Combo(p,25,193,280);
      LabelAt(p,"Porta TCP",325,170,10,true);serverPort=Port(p,325,193);
      fw=Btn(p,"Liberar firewall local",465,187,265,ConfigureFirewall);
      start=Btn(p,"Iniciar servidor",25,245,180,StartServer,true);
      stop=Btn(p,"Parar servidor",218,245,160,StopServer);
      localTest=Btn(p,"Teste USB local",390,245,174,LocalTest);
      state=LabelAt(p,"● PARADO",25,300,14,true);metrics=LabelAt(p,"Enviados: 0    |    Falhas: 0    |    Ativos: 0",25,332,11);
      LabelAt(p,"Monitor de repetições: registra o IP e avisa, sem parar o servidor.",25,358,9);
      LabelAt(p,"Atividade do servidor",25,382,11,true);
      log=new TextBox{Location=new Point(25,411),Size=new Size(812,113),Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,Font=new Font("Consolas",9),Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom};p.Controls.Add(log);
      stop.Enabled=false;
    }
    void BuildClient(Control p) {
      LabelAt(p,"Demais computadores",25,20,18,true);LabelAt(p,"Conecte ao servidor usando o IP que aparece na aba Servidor USB.",25,57);
      LabelAt(p,"IP do servidor",25,99,10,true);remoteIP=Input(p,25,121,280,"");
      LabelAt(p,"Porta TCP",325,99,10,true);clientPort=Port(p,325,121);
      connect=Btn(p,"Testar conexão",465,115,180,TestConnection,true);
      LabelAt(p,"Nome da nova impressora no Windows",25,175,10,true);printerName=Input(p,25,198,530,"PrintFlow HD - Bematech");
      LabelAt(p,"Driver da impressora (instalado neste PC)",25,247,10,true);driver=Combo(p,25,270,530);
      refreshDrivers=Btn(p,"Atualizar drivers",570,264,170,LoadDrivers);
      install=Btn(p,"Instalar no Windows",25,326,230,InstallClient,true);
      test=Btn(p,"Imprimir teste térmico",270,326,230,NetworkTest);
      clientState=new Label{Text="Aguardando conexão.",Location=new Point(25,391),Size=new Size(790,65),ForeColor=muted,Font=new Font("Segoe UI Semibold",11)};p.Controls.Add(clientState);
      LabelAt(p,"Depois da instalação, selecione a nova impressora no seu sistema de vendas.",25,474,10,true);
      LabelAt(p,"Use o driver correto do fabricante. O teste térmico usa dados RAW/ESC-POS.",25,505);
    }
    void BuildDiagnostic(Control p) {
      LabelAt(p,"Diagnóstico e correção do cliente",25,15,18,true);
      LabelAt(p,"Controle somente a fila criada pelo PrintFlow HD. Não altera a impressora USB.",25,51);
      LabelAt(p,"Fila instalada neste computador",25,88,10,true);
      diagQueue=Combo(p,25,111,630);
      Btn(p,"Atualizar",670,104,150,RefreshDiagnostic);
      diagPanel=new Panel{Location=new Point(25,153),Size=new Size(820,350),Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};p.Controls.Add(diagPanel);
      diagConfig=new Label{Text="Selecione a fila.",Location=new Point(0,0),Size=new Size(810,26),ForeColor=muted,Font=new Font("Segoe UI",10)};diagPanel.Controls.Add(diagConfig);
      Btn(diagPanel,"Corrigir loop",0,30,180,RepairLoop,true);
      Btn(diagPanel,"Pausar fila",192,30,142,PauseQueue);
      Btn(diagPanel,"Retomar fila",346,30,142,ResumeQueue);
      Btn(diagPanel,"Verificar configuração",500,30,240,RefreshJobs);
      LabelAt(diagPanel,"Trabalhos pendentes (selecione apenas o teste que quer cancelar)",0,82,10,true);
      diagJobs=new ListBox{Location=new Point(0,106),Size=new Size(810,105),Font=new Font("Segoe UI",10),Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};diagPanel.Controls.Add(diagJobs);
      Btn(diagPanel,"Cancelar selecionado",0,218,208,CancelJob);
      Btn(diagPanel,"Atualizar fila",220,218,150,RefreshJobs);
      Btn(diagPanel,"Teste térmico pela rede",0,273,235,DiagnoseNetwork,true);
      Btn(diagPanel,"Teste pelo Windows",247,273,215,DiagnoseWindows);
      Btn(diagPanel,"Propriedades da fila",474,273,240,QueueProperties);
      diagStatus=new Label{Text="Passo 1: corrigir loop. Passo 2: cancelar apenas testes pendentes. Passo 3: teste térmico.",Location=new Point(25,507),Size=new Size(810,55),ForeColor=ink,Font=new Font("Segoe UI Semibold",10),Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right};p.Controls.Add(diagStatus);
      ((TabPage)p).AutoScrollMinSize=new Size(0,570);
      diagQueue.SelectedIndexChanged+=(a,b)=>{if(!diagBusy)RefreshJobs();};
    }
    QueueInfo SelectedQueue(){
      var q=diagQueue.SelectedItem as QueueInfo;
      if(q==null)throw new IOException("Selecione uma fila PrintFlow instalada. Clique Atualizar, se necessário.");
      return q;
    }
    void Busy(bool on){diagBusy=on;diagPanel.Enabled=!on;diagQueue.Enabled=!on;}
    async void RefreshDiagnostic(){
      if(diagBusy)return;Busy(true);
      try{
        var old=diagQueue.SelectedItem as QueueInfo;var list=await Task.Run(()=>WindowsTools.Queues());
        diagQueue.Items.Clear();diagQueue.Items.AddRange(list);
        int i=Array.FindIndex(list,x=>old!=null&&x.Name==old.Name);
        if(i<0&&list.Length>0)i=0;
        if(i>=0){diagQueue.SelectedIndex=i;await LoadQueueDetails(list[i]);}
        else{diagJobs.Items.Clear();diagConfig.Text="Nenhuma fila PrintFlow instalada neste PC.";diagStatus.Text="Instale a fila na aba Cliente de rede.";}
      }catch(Exception e){diagStatus.Text="Falha: "+e.Message;}finally{Busy(false);}
    }
    async Task LoadQueueDetails(QueueInfo q){
      diagJobs.Items.Clear();
      var config=await Task.Run(()=>WindowsTools.Configuration(q));diagConfig.Text=config;
      var jobs=await Task.Run(()=>WindowsTools.Jobs(q));diagJobs.Items.AddRange(jobs);
    }
    async void RefreshJobs(){if(diagBusy)return;Busy(true);try{await LoadQueueDetails(SelectedQueue());diagStatus.Text="Configuração e fila atualizadas.";}catch(Exception e){diagStatus.Text="Falha: "+e.Message;}finally{Busy(false);}}
    async void RepairLoop(){
      if(diagBusy||!RequireAdmin())return;
      try{
        var q=SelectedQueue();
        if(MessageBox.Show("Pausar somente a fila '"+q.Name+"' e desativar bidirecional/SNMP? Nenhum documento será apagado. Depois revise os trabalhos pendentes antes de retomar.","Corrigir loop",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        Busy(true);diagStatus.Text="Pausando fila e corrigindo comunicação...";
        await Task.Run(()=>WindowsTools.Repair(q));
        await LoadQueueDetails(q);
        diagStatus.Text="Corrigido: fila PAUSADA. Revise os testes pendentes e use o teste térmico de rede antes de retomar.";
      }catch(Exception e){diagStatus.Text="Correção não confirmada. Verifique se a fila ficou pausada. "+e.Message;Error(e);}finally{Busy(false);}
    }
    async void PauseQueue(){
      if(diagBusy||!RequireAdmin())return;Busy(true);
      try{var q=SelectedQueue();await Task.Run(()=>WindowsTools.Pause(q));await LoadQueueDetails(q);diagStatus.Text="Fila pausada. Nenhum documento foi excluído.";}
      catch(Exception e){diagStatus.Text="Falha: "+e.Message;Error(e);}finally{Busy(false);}
    }
    async void ResumeQueue(){
      if(diagBusy||!RequireAdmin())return;
      try{var q=SelectedQueue();
        if(MessageBox.Show("Retomar a fila '"+q.Name+"'? Trabalhos pendentes podem imprimir. Confira o papel e a fila antes de continuar.","Retomar fila",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        Busy(true);await Task.Run(()=>WindowsTools.Resume(q));await LoadQueueDetails(q);diagStatus.Text="Fila retomada. Envie apenas um teste pelo Windows.";
      }catch(Exception e){diagStatus.Text="Falha: "+e.Message;Error(e);}finally{Busy(false);}
    }
    async void CancelJob(){
      if(diagBusy||!RequireAdmin())return;
      try{var q=SelectedQueue();var j=diagJobs.SelectedItem as JobInfo;
        if(j==null)throw new IOException("Selecione o trabalho de teste que deseja cancelar.");
        if(MessageBox.Show("Cancelar somente "+j.ToString()+"? Não cancele documentos de venda sem conferência.","Cancelar trabalho",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        Busy(true);await Task.Run(()=>WindowsTools.Cancel(q,j));await LoadQueueDetails(q);diagStatus.Text="Trabalho selecionado cancelado.";
      }catch(Exception e){diagStatus.Text="Falha: "+e.Message;Error(e);}finally{Busy(false);}
    }
    async void DiagnoseNetwork(){
      if(diagBusy)return;Busy(true);
      try{var q=SelectedQueue();
        if(MessageBox.Show("Enviar um único teste térmico RAW diretamente ao servidor, sem driver? Ligue o servidor antes.","Teste de rede",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        using(var c=await WindowsTools.Connect(q.IP,q.Number)){byte[] bytes=Relay.TestBytes();await c.GetStream().WriteAsync(bytes,0,bytes.Length);c.Client.Shutdown(SocketShutdown.Send);}
        diagStatus.Text="Teste enviado. Confira se saiu papel. A fila Windows pode permanecer pausada durante este teste.";
      }catch(Exception e){diagStatus.Text="Falha: "+e.Message;Error(e);}finally{Busy(false);}
    }
    async void QueueProperties(){
      if(diagBusy)return;Busy(true);
      try{var q=SelectedQueue();await Task.Run(()=>WindowsTools.OpenProperties(q));diagStatus.Text="Propriedades do Windows abertas para a fila selecionada.";}
      catch(Exception e){diagStatus.Text="Falha: "+e.Message;Error(e);}finally{Busy(false);}
    }
    async void DiagnoseWindows(){
      if(diagBusy)return;
      try{var q=SelectedQueue();
        if(MessageBox.Show("Enviar um único teste pelo driver Windows? A fila deve estar retomada. Não reenvie se não sair papel.","Teste pelo Windows",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        Busy(true);await Task.Run(()=>WindowsTools.WindowsTest(q));await LoadQueueDetails(q);
        diagStatus.Text="Teste encaminhado ao Windows. Confira papel e atividade do servidor; isto não confirma impressão física.";
      }catch(Exception e){diagStatus.Text="Falha: "+e.Message;Error(e);}finally{Busy(false);}
    }
    void RefreshServer() {
      string old=Selected(printer),ip=Selected(localIP);if(old=="")old=prefs.Get("serverPrinter");if(ip=="")ip=prefs.Get("serverIP");
      printer.Items.Clear();foreach(string p in PrinterSettings.InstalledPrinters)printer.Items.Add(p);
      int i=printer.Items.IndexOf(old);if(i<0&&old=="")for(int j=0;j<printer.Items.Count;j++)if(printer.Items[j].ToString().IndexOf("4200",StringComparison.OrdinalIgnoreCase)>=0&&!printer.Items[j].ToString().StartsWith("PrintFlow",StringComparison.OrdinalIgnoreCase)){i=j;break;}if(i>=0)printer.SelectedIndex=i;
      localIP.Items.Clear();localIP.Items.AddRange(WindowsTools.LocalAddresses());i=localIP.Items.IndexOf(ip);if(i>=0)localIP.SelectedIndex=i;else if(ip==""&&localIP.Items.Count==1)localIP.SelectedIndex=0;else if(ip!="") {state.Text="● IP SALVO INDISPONÍVEL — selecione o IP atual";state.ForeColor=Color.FromArgb(172,60,35);}
    }
    async void LoadDrivers(){refreshDrivers.Enabled=false;try{string old=Selected(driver);if(old=="")old=prefs.Get("clientDriver");var list=await Task.Run(()=>WindowsTools.Drivers());driver.Items.Clear();driver.Items.AddRange(list);int i=driver.Items.IndexOf(old);if(i<0)for(int j=0;j<list.Length;j++)if(list[j].IndexOf("4200",StringComparison.OrdinalIgnoreCase)>=0){i=j;break;}if(i>=0)driver.SelectedIndex=i;
        if(string.IsNullOrWhiteSpace(remoteIP.Text)){
          var existing=await Task.Run(()=>WindowsTools.Queues());
          if(existing.Length==1&&string.IsNullOrWhiteSpace(remoteIP.Text)){
            remoteIP.Text=existing[0].IP;clientPort.Value=existing[0].Number;printerName.Text=existing[0].Name;SavePreferences();
          }
        }
      }catch(Exception e){clientState.Text="Não foi possível listar drivers ou filas: "+e.Message;}finally{refreshDrivers.Enabled=true;}}
    void SavePreferences(bool failOnError=false){
      try{
        prefs.Set("serverIP",Selected(localIP));prefs.Set("serverPrinter",Selected(printer));
        prefs.Set("serverPort",serverPort.Value.ToString());prefs.Set("clientPort",clientPort.Value.ToString());
        prefs.Set("clientPrinterName",printerName.Text.Trim());prefs.Set("clientDriver",Selected(driver));
        IPAddress ip;string entered=remoteIP.Text.Trim();
        if(entered.Split('.').Length==4&&IPAddress.TryParse(entered,out ip)&&WindowsTools.PrivateIP(ip))prefs.Set("clientIP",ip.ToString());
        prefs.Save();
      }catch(Exception e){if(failOnError)throw;if(!saveWarning&&!closing){saveWarning=true;MessageBox.Show("Não foi possível salvar as preferências: "+e.Message,"PrintFlow HD");}}
    }
    void Log(string message){
      // Evita acumular milhares de chamadas BeginInvoke durante tráfego intenso.
      lock(logGate){
        if(logPending.Count>=400){logPending.Dequeue();logOmitted++;}
        logPending.Enqueue(DateTime.Now.ToString("HH:mm:ss")+"  "+message+Environment.NewLine);
      }
    }
    void FlushLog(){
      var batch=new StringBuilder();
      lock(logGate){
        if(logOmitted>0){batch.AppendLine("Histórico: "+logOmitted+" mensagens antigas omitidas (limite de exibição).");logOmitted=0;}
        for(int i=0;i<80&&logPending.Count>0;i++)batch.Append(logPending.Dequeue());
      }
      if(batch.Length==0)return;
      if(log.TextLength>18000)log.Text=log.Text.Substring(log.TextLength/2);
      log.AppendText(batch.ToString());
    }
    void Error(Exception e){MessageBox.Show(e.Message,"PrintFlow HD",MessageBoxButtons.OK,MessageBoxIcon.Error);}
    bool RequireAdmin(){if(WindowsTools.IsAdmin())return true;MessageBox.Show("Feche e abra o PrintFlow HD como administrador para configurar a porta ou o firewall.","Permissão necessária");return false;}
    void ValidateServer(){if(Selected(printer)=="")throw new Exception("Selecione a impressora USB.");if(Selected(localIP)=="")throw new Exception("Selecione o endereço IPv4 da rede local.");if(Selected(printer).StartsWith("PrintFlow",StringComparison.OrdinalIgnoreCase))throw new Exception("Escolha a impressora física USB, não a fila cliente.");}
    void BeginRelay(){
      ValidateServer();
      relay.Start(IPAddress.Parse(Selected(localIP)),(int)serverPort.Value,Selected(printer));
      prefs.Set("autoBlocked","0");
      state.Text="● ONLINE   "+Selected(localIP)+":"+serverPort.Value;state.ForeColor=Color.FromArgb(10,130,85);
      Log("Servidor iniciado. Minimize na bandeja para manter o serviço em execução.");
      start.Enabled=false;stop.Enabled=true;printer.Enabled=localIP.Enabled=serverPort.Enabled=refreshServer.Enabled=false;UpdateTray();
    }
    void StartServer(){
      if(relay.Running)return;
      CancelAutoStart();
      try{
        ValidateServer();
        if(!StartupPolicy.IsServer(prefs)&&MessageBox.Show("Confirma que a impressora física está conectada por USB a ESTE computador? Este é o servidor. Nos clientes, use apenas a fila do Windows.","Configurar servidor",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
        BeginRelay();
        prefs.Set("serverRole","1");
        if(StartupPolicy.EnableOnStart(prefs)){
          prefs.Set("autoServer","1");prefs.Set("serverAutoChoice","1");launchServer.Checked=true;
          try{SavePreferences(true);StartupRegistration.Set(true);RefreshStartupStatus();Log("Início automático do servidor registrado. "); }
          catch(Exception e){startupStatus.Text="Servidor online, mas não foi possível registrar o início automático: "+e.Message;Log(startupStatus.Text);Notify("Servidor online",startupStatus.Text,ToolTipIcon.Warning);}
        }else SavePreferences();
      }catch(Exception e){Error(e);}finally{if(!relay.Running&&!autoPending)LockServerControls(false);UpdateTray();}
    }
    void StopServer(){
      CancelAutoStart();relay.Stop();state.Text="● PARADO";state.ForeColor=ink;Log("Servidor parado manualmente. A opção de inicialização permanece salva.");
      LockServerControls(false);UpdateTray();
    }
    void UpdateMetrics(){
      FlushLog();
      trafficStatus.Text="Consultas reconhecidas: "+relay.Queries+"  |  Fluxos curtos desconhecidos: "+relay.ShortUnknown+"\r\nConexões sem dados: "+relay.ConnectionChecks+"  |  Avisos de repetição: "+relay.RepeatAlerts;
      captureButton.Enabled=!relay.Capturing;
      if(automaticUpdates.Checked&&!updateBusy&&DateTime.UtcNow>=nextCheck)CheckUpdates(false);
      if(!relay.Running&&!autoPending&&!start.Enabled&&relay.NetworkError!=""){
        state.Text="● PARADO — FALHA DE REDE";state.ForeColor=Color.FromArgb(172,60,35);
        start.Enabled=true;stop.Enabled=false;printer.Enabled=localIP.Enabled=serverPort.Enabled=refreshServer.Enabled=true;
        Notify("Falha de rede",relay.NetworkError,ToolTipIcon.Warning);
      }
      UpdateTray();
      metrics.Text="Enviados: "+relay.Accepted+" | Falhas: "+relay.Failed+" | Ativos: "+relay.Active+" | Repetições: "+relay.RepeatAlerts+" | Rejeitados: "+(relay.Blocked+relay.BusyRejected);
    }
    async void ConfigureFirewall(){if(!RequireAdmin())return;try{ValidateServer();string ip=Selected(localIP);int p=(int)serverPort.Value;if(MessageBox.Show("Permitir conexões TCP "+p+" para este programa somente na sub-rede local e em perfis Privado/Domínio?","Firewall",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;fw.Enabled=false;await Task.Run(()=>WindowsTools.Firewall(ip,p));Log("Regra de firewall criada para a rede local.");MessageBox.Show("Regra criada. A rede precisa estar no perfil Privado ou Domínio.","PrintFlow HD");}catch(Exception e){Error(e);}finally{fw.Enabled=true;}}
    async void LocalTest(){try{if(Selected(printer)=="")throw new Exception("Selecione a impressora física.");if(MessageBox.Show("Enviar um pequeno teste de impressão RAW à impressora escolhida?","Teste USB",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;string p=Selected(printer);localTest.Enabled=false;int id=await Task.Run(()=>relay.LocalTest(p));Log("Teste USB enviado ao spooler, trabalho #"+id+". Confira o papel.");}catch(Exception e){Error(e);}finally{localTest.Enabled=true;}}
    string GetRemote(){IPAddress ip;if(remoteIP.Text.Trim().Split('.').Length!=4||!IPAddress.TryParse(remoteIP.Text.Trim(),out ip)||!WindowsTools.PrivateIP(ip))throw new Exception("Informe o IPv4 privado do servidor, ex.: 192.168.1.50.");SavePreferences();return ip.ToString();}
    async void TestConnection(){connect.Enabled=false;try{string ip=GetRemote();int p=(int)clientPort.Value;using(var c=await WindowsTools.Connect(ip,p)){}clientState.Text="Conexão TCP estabelecida. Agora instale a impressora ou faça o teste térmico.";}catch(Exception e){clientState.Text="Falha: "+e.Message+" Confira o IP, firewall e servidor."; }finally{connect.Enabled=true;}}
    async void NetworkTest(){test.Enabled=false;try{string ip=GetRemote();int p=(int)clientPort.Value;if(MessageBox.Show("Enviar um pequeno teste térmico de rede?","Teste",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;using(var c=await WindowsTools.Connect(ip,p)){var bytes=Relay.TestBytes();await c.GetStream().WriteAsync(bytes,0,bytes.Length);c.Client.Shutdown(SocketShutdown.Send);}clientState.Text="Dados enviados. Confira o papel e o registro do servidor (envio não confirma impressão física).";}catch(Exception e){clientState.Text="Falha: "+e.Message;}finally{test.Enabled=true;}}
    async void InstallClient(){if(!RequireAdmin())return;install.Enabled=false;try{string ip=GetRemote();int p=(int)clientPort.Value;string name=printerName.Text.Trim(),d=Selected(driver);if(name==""||d=="")throw new Exception("Informe o nome e selecione o driver correto já instalado neste PC.");using(var c=await WindowsTools.Connect(ip,p)){}await Task.Run(()=>WindowsTools.Install(ip,p,name,d));clientState.Text="Impressora instalada. Selecione '"+name+"' no sistema de vendas e confira uma impressão real."; }catch(Exception e){clientState.Text="Falha: "+e.Message;Error(e);}finally{install.Enabled=true;}}
  }
}
