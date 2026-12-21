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
