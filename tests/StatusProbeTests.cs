using System;
namespace PrintFlowHD {
  static class StatusProbeTests {
    static void Expect(bool b,string name){if(!b)throw new Exception("Falhou: "+name);}
    static void Main(){
      Expect(StatusProbe.Classify(new byte[]{0x10,4,1},"ESC/POS")!=null,"ESC/POS DLE EOT");
      Expect(StatusProbe.Classify(new byte[]{0x10,4,1,0x10,4,4},"ESC/POS")!=null,"duas consultas");
      Expect(StatusProbe.Classify(new byte[]{0x1d,0xf8,0x31,5},"ESC/Bema")!=null,"Bema");
      Expect(StatusProbe.Classify(new byte[]{0x10,4,1},"ESC/Bema")==null,"modo errado");
      Expect(StatusProbe.Classify(new byte[]{5},"ESC/POS")==null,"modo errado 2");
      Expect(StatusProbe.Classify(new byte[]{0x10,4,1,65},"ESC/POS")==null,"texto junto");
      Expect(StatusProbe.Classify(new byte[]{65,0x10,4,1},"ESC/POS")==null,"texto antes");
      Expect(StatusProbe.Classify(new byte[]{0x10,4},"ESC/POS")==null,"truncado");
      Expect(StatusProbe.Classify(new byte[7],"Automático")==null,"7 bytes não bastam");
      Expect(StatusProbe.Classify(new byte[]{0x10,4,0},"ESC/POS")==null,"n inválido");
      Expect(StatusProbe.Classify(new byte[0],"Automático")==null,"vazio");
      Console.WriteLine("11 testes do classificador passaram.");
    }
  }
}
