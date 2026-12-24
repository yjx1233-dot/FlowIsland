# Visual integration test for an already running FlowIsland. No screenshots are saved.
param([switch]$MeasureOnly)
$ErrorActionPreference = 'Stop'
Add-Type -ReferencedAssemblies System.Drawing,System.Windows.Forms -TypeDefinition @'
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;

public sealed class IslandBackdrop : Form
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int X, Y, Right, Bottom; }
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(long p);
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get { var p=base.CreateParams; p.ExStyle |= 0x08000088; return p; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.FromArgb(55,65,80));
        using(var brush=new SolidBrush(Color.FromArgb(185,195,210)))
        for(int i=0;i<Width;i+=4) e.Graphics.FillRectangle(brush,i,0,2,Height);
    }

    static double Contrast(int x,int y)
    {
        using(var b=new Bitmap(32,6))
        using(var g=Graphics.FromImage(b))
        {
            g.CopyFromScreen(x,y,0,0,b.Size,CopyPixelOperation.SourceCopy);
            double diff=0;
            for(int i=0;i<30;i++)
            for(int j=0;j<6;j++) diff+=Math.Abs(b.GetPixel(i,j).G-b.GetPixel(i+2,j).G);
            return diff/180;
        }
    }

    public static bool Run()
    {
        IntPtr app=FindWindow(null,"FlowIsland");
        Rect r;
        if (!IsWindowVisible(app) || !GetWindowRect(app,out r)) throw new Exception("Show FlowIsland before testing.");
        using(var test=new IslandBackdrop())
        {
            test.FormBorderStyle=FormBorderStyle.None;
            test.ShowInTaskbar=false;
            test.StartPosition=FormStartPosition.Manual;
            test.TopMost=true;
            int w=r.Right-r.X,h=r.Bottom-r.Y;
            test.Bounds=new Rectangle(r.X-48,r.Y,w+96,h);
            test.Show();
            SetWindowPos(test.Handle,new IntPtr(-1),0,0,0,0,0x53);
            if(!SetWindowPos(test.Handle,app,0,0,0,0,0x13)) throw new Exception("Unable to stack test background.");
            test.Refresh();
            Application.DoEvents();
            for(int i=0;i<18;i++){Application.DoEvents(); Thread.Sleep(20);}
            bool ok=true;
            foreach(var p in new[]{new Point(-40,18),new Point(4,18),new Point(w-38,h/2),
                                   new Point(w/2-16,h-15),new Point(w/2-16,h/2)})
            {
                int x=r.X+p.X,y=r.Y+p.Y;
                var hit=WindowFromPoint(((long)(y+3)<<32)|(uint)(x+16));
                if(hit==app && p.Y==h/2 && p.X==w/2-16) continue;
                if(hit!=test.Handle) throw new Exception("Test surface obscured or hit-test failed.");
                double d=Contrast(x,y);
                Console.WriteLine("x={0} y={1}: stripe contrast {2:F1}/130",p.X,p.Y,d);
                ok &= d>=127;
            }
            return ok;
        }
    }
}
'@
if (![IslandBackdrop]::Run() -and !$MeasureOnly) { throw 'Unexpected blur outside the island' }
