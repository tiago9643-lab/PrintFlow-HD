using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace PrintFlowHD {
  static class MainTabsTests {
    [DllImport("user32.dll",CharSet=CharSet.Auto)]
    static extern IntPtr SendMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
    static int count;
    static void Expect(bool b,string name){if(!b)throw new Exception("Falhou: "+name);count++;}
    [STAThread]
    static void Main(){
      Application.EnableVisualStyles();
      Application.SetCompatibleTextRenderingDefault(false);
      using(var form=new Form{Size=new Size(920,710)})
      using(var tabs=new MainTabs(Color.White)){
        form.Controls.Add(tabs);
        var formHandle=form.Handle;
        var handle=tabs.Handle;
        // Check the actual Windows native control, not just managed collection.
        Expect(tabs.TabPages.Count==8,"oito abas gerenciadas");
        Expect(SendMessage(handle,0x1304,IntPtr.Zero,IntPtr.Zero).ToInt32()==8,"oito abas no controle nativo Windows");
        Expect(tabs.TabPages[2]==tabs.Smart&&tabs.Smart.Text=="INTELIGENTE","aba Inteligente na terceira posição");
        Expect(tabs.Smart.Parent==tabs,"aba Inteligente vinculada ao controle");
        Expect(tabs.GetTabRect(2).Width>0&&tabs.GetTabRect(2).Height>0,"cabeçalho Inteligente tem área");
        tabs.SelectedTab=tabs.Smart;
        Expect(tabs.SelectedIndex==2&&SendMessage(handle,0x130B,IntPtr.Zero,IntPtr.Zero).ToInt32()==2,"seleção da aba Inteligente funciona no Windows");
        Expect(tabs.TabPages.Cast<TabPage>().Select(x=>x.Text).Distinct().Count()==8,"todos os títulos são distintos");
      }
      Console.WriteLine(count+" testes de abas do Windows passaram (incluindo a aba Inteligente nativa).");
    }
  }
}
