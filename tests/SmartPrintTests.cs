using System;
using System.IO;
namespace PrintFlowHD {
  static class SmartPrintTests {
    static int count;
    static void Expect(bool b,string name){if(!b)throw new Exception("Falhou: "+name);count++;}
    static void Main(){
      var c=new SmartConfig{A4="Epson L3150",Thermal="PrintFlow HD - Bematech",A4Rules=SmartRules.DefaultA4,ThermalRules=SmartRules.DefaultThermal};
      Expect(SmartRules.Classify("DANFE - Chrome",c)==SmartRoute.A4,"DANFE");
      Expect(SmartRules.Classify("Nota NF-e",c)==SmartRoute.A4,"NF-e");
      Expect(SmartRules.Classify("NFC-e",c)==SmartRoute.Thermal,"NFC-e");
      Expect(SmartRules.Classify("NFCe",c)==SmartRoute.Thermal,"NFCe");
      Expect(SmartRules.Classify("Comprovante Pix",c)==SmartRoute.Thermal,"Pix");
      Expect(SmartRules.Classify("Cupom fiscal",c)==SmartRoute.Thermal,"cupom");
      Expect(SmartRules.Classify("DANFE NFC-e",c)==SmartRoute.Unknown,"ambiguidade");
      Expect(SmartRules.Classify("PIXEL",c)==SmartRoute.Unknown,"palavra inteira");
      Expect(SmartRules.Classify("Sistema de vendas",c)==SmartRoute.Unknown,"título genérico");
      Expect(SmartRules.Classify(null,c)==SmartRoute.Unknown,"sem título");
      // Synthetic 44-digit keys; no actual invoice/customer data.
      string a4key=new string('1',20)+"55"+new string('0',22);
      string tkey=new string('2',20)+"65"+new string('0',22);
      string url="https://api.focusnfe.com.br/arquivos/teste/202612/DANFEs/";
      Expect(SmartRules.FocusModel(url+a4key+".pdf?qw=80&qh=80")==SmartRoute.A4,"Focus NF-e modelo 55 mesmo com parâmetros de papel 80");
      Expect(SmartRules.FocusModel(url+tkey+".pdf")==SmartRoute.Thermal,"Focus NFC-e modelo 65");
      Expect(SmartRules.FocusModel("api.focusnfe.com.br/arquivos/teste/DANFEs/"+a4key+".pdf")==SmartRoute.A4,"barra sem https");
      Expect(SmartRules.FocusModel("https://focusnfe.com.br.example.org/DANFEs/"+a4key+".pdf")==SmartRoute.Unknown,"domínio falso");
      Expect(SmartRules.FocusModel("https://example.org/DANFEs/"+a4key+".pdf")==SmartRoute.Unknown,"domínio não reconhecido");
      Expect(SmartRules.FocusModel(url+"12345.pdf")==SmartRoute.Unknown,"chave incompleta");
      Expect(SmartRules.FocusModel(url+new string('1',44)+".pdf")==SmartRoute.Unknown,"modelo desconhecido");
      Expect(SmartRules.FocusModel(url+a4key+".xml")==SmartRoute.Unknown,"somente PDF");
      Expect(SmartRules.FocusModel("https://api.focusnfe.com.br/other/"+a4key+".pdf")==SmartRoute.Unknown,"pasta não reconhecida");
      Expect(SmartRules.Classify("Imprimir",url+a4key+".pdf",c)==SmartRoute.A4,"título genérico com chave NF-e");
      Expect(SmartRules.Classify("DANFE",url+tkey+".pdf",c)==SmartRoute.Thermal,"modelo 65 é mais específico");
      Expect(SmartRules.Classify("Comprovante Pix","",c)==SmartRoute.Thermal,"fallback título Pix");
      Expect(SmartRules.Classify("Sistema","https://vendas.example/pix/123",c)==SmartRoute.Thermal,"caminho Pix");
      Expect(SmartRules.Classify("Sistema","https://vendas.example/danfe/123",c)==SmartRoute.A4,"caminho DANFE");
      Expect(SmartRules.Classify("Sistema","https://vendas.example/123?tipo=pix",c)==SmartRoute.Unknown,"ignora parâmetros");
      Expect(SmartRules.Classify("DANFE","https://vendas.example/pix/123",c)==SmartRoute.Unknown,"conflito título e caminho");
      Expect(WindowsRouting.Target(SmartRoute.A4,c)==c.A4&&WindowsRouting.Target(SmartRoute.Thermal,c)==c.Thermal&&WindowsRouting.Target(SmartRoute.Unknown,c)=="","destinos precisos e categoria desconhecida sem destino");
      c.A4Rules="RELATÓRIO";
      Expect(SmartRules.Classify("Relatorio de vendas",c)==SmartRoute.A4,"regra personalizada sem acento");
      string dir=Path.Combine(Path.GetTempPath(),"PrintFlowSmart-"+Guid.NewGuid().ToString("N"));
      string file=Path.Combine(dir,"prefs.txt");
      try{
        var p=new Preferences(file);
        Expect(!SmartPolicy.Enabled(p)&&!SmartPolicy.RunAtLogon(p),"assistente desativado por padrão");
        p.Set("smartEnabled","1");p.Set("smartA4",c.A4);
        Expect(!SmartPolicy.Enabled(p),"destino incompleto");
        p.Set("smartThermal","EPSON L3150");
        Expect(!SmartPolicy.Enabled(p),"destinos iguais");
        p.Set("smartThermal",c.Thermal);
        Expect(SmartPolicy.Enabled(p)&&!SmartPolicy.RunAtLogon(p),"assistente sem auto início");
        Expect(!SmartPolicy.WindowsMode(p),"não altera padrão sem consentimento");
        p.Set("smartWindowsConsent","1");
        Expect(SmartPolicy.WindowsMode(p),"modo Windows com consentimento");
        p.Set("smartStartup","1");p.Set("smartA4Rules",c.A4Rules);p.Save();
        p=new Preferences(file);
        Expect(SmartPolicy.RunAtLogon(p)&&!StartupPolicy.AutoEnabled(p)&&!StartupPolicy.IsServer(p),"assistente não inicia servidor");
        Expect(SmartPolicy.Config(p).A4Rules==c.A4Rules&&SmartPolicy.Config(p).Thermal==c.Thermal,"preferências persistidas");
        p.Set("smartEnabled","0");p.Save();
        Expect(!SmartPolicy.RunAtLogon(new Preferences(file)),"desativação persistida");
      }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
      Console.WriteLine(count+" testes de impressão inteligente passaram.");
    }
  }
}
