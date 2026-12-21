using System;
using System.Collections.Generic;
namespace PrintFlowHD {
  // Reconhece apenas fluxos compostos INTEIRAMENTE por consultas documentadas.
  // Não procura sequências dentro de um comprovante (podem ocorrer em imagens).
  static class StatusProbe {
    public static string Classify(byte[] b, string mode) {
      if(b==null||b.Length==0||b.Length>32)return null;
      var names=new List<string>();
      int i=0;
      while(i<b.Length){
        int rest=b.Length-i;
        if(mode!="ESC/Bema"&&rest>=3&&b[i]==0x10&&b[i+1]==0x04&&b[i+2]>=1&&b[i+2]<=4){
          names.Add("ESC/POS DLE EOT "+b[i+2]);i+=3;
        }else if(mode!="ESC/POS"&&rest>=3&&b[i]==0x1D&&b[i+1]==0xF8&&b[i+2]==0x31){
          names.Add("ESC/Bema GS F8 31");i+=3;
        }else if(mode!="ESC/POS"&&b[i]==0x05){
          names.Add("ESC/Bema ENQ");i++;
        }else return null;
      }
      return string.Join(" + ",names.ToArray());
    }
    public static string Hex(byte[] b){return BitConverter.ToString(b).Replace("-"," ");}
  }
}
