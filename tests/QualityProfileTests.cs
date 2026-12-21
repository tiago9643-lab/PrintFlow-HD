using System;
using System.Drawing.Printing;
using System.IO;
namespace PrintFlowHD {
  static class QualityProfileTests {
    static void Expect(bool b,string name){if(!b)throw new Exception("Falhou: "+name);}
    static void Main(){
      var paper=new PaperSize("80 mm",315,1181);paper.RawKind=256;
      var res=new PrinterResolution{Kind=PrinterResolutionKind.Custom,X=203,Y=203};
      var a=QualityProfile.From(paper,res,false);
      var b=QualityProfile.Parse(a.Serialize());
      Expect(b!=null&&b.PaperMatches(paper)&&b.ResolutionMatches(res)&&!b.Landscape,"roundtrip");
      Expect(QualityProfile.Key("MP-4200 TH")==QualityProfile.Key("mp-4200 th"),"mesma fila maiúsculas");
      Expect(QualityProfile.Key("MP-4200 TH")!=QualityProfile.Key("PrintFlow HD - Bematech"),"filas separadas");
      Expect(QualityProfile.Parse("1,0,2,3,4,5,0")==null,"papel inválido");
      Expect(QualityProfile.Parse("invalido")==null,"perfil inválido");
      var snapshot=new QualitySnapshot{Printer="MP-4200 TH",Papers=new[]{new PaperChoice{Value=paper}},Resolutions=new[]{new ResolutionChoice{Value=res}},PaperIndex=0,ResolutionIndex=0,Landscape=false};
      Expect(b.Matches(snapshot),"confirmação exata");
      snapshot.Landscape=true;Expect(!b.Matches(snapshot),"driver mudou orientação");
      string dir=Path.Combine(Path.GetTempPath(),"PrintFlowQuality-"+Guid.NewGuid().ToString("N"));
      string path=Path.Combine(dir,"settings.txt");
      try{
        var p=new Preferences(path);p.Set(QualityProfile.Key("MP-4200 TH"),a.Serialize());
        var c=QualityProfile.From(paper,res,true);p.Set(QualityProfile.Key("PrintFlow HD - Bematech"),c.Serialize());p.Save();
        var restart=new Preferences(path);
        Expect(!QualityProfile.Parse(restart.Get(QualityProfile.Key("MP-4200 TH"))).Landscape,"persistência após reiniciar");
        Expect(QualityProfile.Parse(restart.Get(QualityProfile.Key("PrintFlow HD - Bematech"))).Landscape,"persistência por fila");
        restart.Set(QualityProfile.Key("MP-4200 TH"),c.Serialize());restart.Save();
        Expect(QualityProfile.Parse(new Preferences(path).Get(QualityProfile.Key("MP-4200 TH"))).Landscape,"atualização do perfil salvo");
      }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
      Console.WriteLine("10 testes de perfil de qualidade passaram.");
    }
  }
}
