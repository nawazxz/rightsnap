// Drives the real gesture with synthetic mouse input over its own window. Moves the mouse for a few seconds.
using System; using System.Drawing; using System.Threading; using System.Windows.Forms; using System.Runtime.InteropServices;
class T : Form {
  [DllImport("user32.dll")] static extern void mouse_event(uint f,int x,int y,uint d,UIntPtr e);
  [DllImport("user32.dll")] static extern void keybd_event(byte k,byte s,uint f,UIntPtr e);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
  static int rights, lefts, ctrls, shifts, fails;
  protected override void OnPaint(PaintEventArgs e){ e.Graphics.Clear(Color.Red); e.Graphics.FillRectangle(Brushes.Blue,200,0,400,400); }
  protected override void OnMouseUp(MouseEventArgs e){ if(e.Button==MouseButtons.Right) rights++; if(e.Button==MouseButtons.Left){ lefts++; if((ModifierKeys&Keys.Control)!=0) ctrls++; if((ModifierKeys&Keys.Shift)!=0) shifts++; } }
  static void Wait(int ms){ int t=Environment.TickCount; while(Environment.TickCount-t<ms){ Application.DoEvents(); Thread.Sleep(5);} }
  static void Ev(uint f){ mouse_event(f,0,0,0,UIntPtr.Zero); Wait(60); }
  static void Drag(Point a, Point b){ for(int i=1;i<=20;i++){ int x=a.X+(b.X-a.X)*i/20, y=a.Y+(b.Y-a.Y)*i/20; Size z=Screen.PrimaryScreen.Bounds.Size; mouse_event(0x8001,(x*65536+z.Width-1)/z.Width,(y*65536+z.Height-1)/z.Height,0,UIntPtr.Zero); Wait(12); if(i==20&&Cursor.Position!=b) Console.WriteLine("note: pointer at "+Cursor.Position+" wanted "+b);} }
  static void Key(byte k,bool up){ keybd_event(k,0,up?2u:0u,UIntPtr.Zero); Wait(30); }
  static void Check(string n,bool ok,string d){ Console.WriteLine((ok?"PASS ":"FAIL ")+n+"  "+d); if(!ok) fails++; }
  static void ShotCheck(string n){ Image i=Clipboard.GetImage(); if(i==null){Check(n,false,"no image");return;} Bitmap b=new Bitmap(i);
    Check(n,b.Width==200&&b.Height==150&&b.GetPixel(5,5).ToArgb()==Color.Red.ToArgb()&&b.GetPixel(99,75).ToArgb()==Color.Red.ToArgb()&&b.GetPixel(100,75).ToArgb()==Color.Blue.ToArgb()&&b.GetPixel(195,145).ToArgb()==Color.Blue.ToArgb(),b.Width+"x"+b.Height); }
  [STAThread] static int Main(){
    SetProcessDpiAwarenessContext(new IntPtr(-4));
    IDataObject old=Clipboard.GetDataObject(); string txt=Clipboard.ContainsText()?Clipboard.GetText():null; Image img=Clipboard.ContainsImage()?Clipboard.GetImage():null; var files=Clipboard.ContainsFileDropList()?Clipboard.GetFileDropList():null;
    Point home=Cursor.Position;
    T f=new T(); f.FormBorderStyle=FormBorderStyle.None; f.StartPosition=FormStartPosition.Manual; f.Bounds=new Rectangle(500,300,600,400); f.TopMost=true; f.Show(); f.Activate(); Wait(400);
    Point a=new Point(600,350), b=new Point(800,500);
    // Never click on anything but our own window.
    foreach(Point p in new Point[]{a,b,new Point(905,605)}) if(WindowFromPoint(p)!=f.Handle){ Console.WriteLine("STOPPED: test window is not in front, nothing was clicked"); return 99; }
    Cursor.Position=a; Wait(50); Ev(8); Ev(16); Check("right-click untouched",rights==1,""); rights=0; Ev(8); Drag(a,b); Ev(16); Check("right-drag untouched",rights==1,"");
    lefts=0; Cursor.Position=a; Ev(2); Drag(a,b); Ev(4); Check("plain left-drag untouched",lefts==1,"");
    lefts=0; ctrls=0; Cursor.Position=a; Key(17,false); Ev(2); Ev(4); Key(17,true); Wait(100); Check("Ctrl+click reaches app with Ctrl",lefts==1&&ctrls==1,lefts+"/"+ctrls);
    IntPtr fg=GetForegroundWindow();
    lefts=0; Clipboard.Clear(); Cursor.Position=a; Key(17,false); Ev(2); Drag(a,b);
    using(Bitmap s=new Bitmap(600,400)){ using(Graphics g=Graphics.FromImage(s)) g.CopyFromScreen(500,300,0,0,s.Size); s.Save(Environment.GetCommandLineArgs()[1]); }
    Ev(4); Key(17,true); Wait(300); ShotCheck("Ctrl+drag copies exact area"); Check("drag not leaked",lefts==0,""); Check("focus kept",fg==GetForegroundWindow(),"");
    var png=Clipboard.GetData("PNG") as System.IO.MemoryStream; bool pok=false; if(png!=null) using(Image pi=Image.FromStream(png)) pok=pi.Width==200&&pi.Height==150; Check("PNG entry for browsers",pok,"");
    Point c1=new Point(805,505), c2=new Point(905,605); Cursor.Position=a; Key(17,false); Ev(2); Drag(a,b); Ev(4); Wait(100); using(Bitmap s=new Bitmap(300,150)){ using(Graphics g=Graphics.FromImage(s)) g.CopyFromScreen(780,470,0,0,s.Size); s.Save(Environment.GetCommandLineArgs()[1]+".label.png"); }
    Cursor.Position=c1; Ev(2); Drag(c1,c2); Ev(4); Key(17,true); Wait(300); Bitmap q=new Bitmap(Clipboard.GetImage()); bool clean=q.Width==100; for(int x=0;x<q.Width;x+=3) for(int y=0;y<q.Height;y+=3) if(q.GetPixel(x,y).ToArgb()!=Color.Blue.ToArgb()) clean=false; Check("label not in next picture",clean,q.Width+"x"+q.Height);
    Clipboard.Clear(); Cursor.Position=b; Key(17,false); Ev(2); Drag(b,a); Key(17,true); Ev(4); Wait(300); ShotCheck("backwards, Ctrl released early");
    Clipboard.Clear(); lefts=0; Cursor.Position=a; Key(17,false); Ev(2); Drag(a,b); Key(27,false); Key(27,true); Ev(4); Key(17,true); Wait(300); Check("Esc cancels, no Start menu",!Clipboard.ContainsImage()&&lefts==0&&fg==GetForegroundWindow(),"");
    rights=0; Cursor.Position=a; Key(17,false); Ev(2); Drag(a,b); Ev(8); Ev(16); Ev(4); Key(17,true); Wait(200); Check("right-click cancels",!Clipboard.ContainsImage()&&rights==0&&lefts==0,"");
    Key(17,false);Key(18,false);Key(83,false);Key(83,true);Key(18,true);Key(17,true); Wait(300); Cursor.Position=a; Ev(2); Drag(a,b); Ev(4); Wait(300); ShotCheck("Ctrl+Alt+S then drag"); Check("nothing leaked",lefts==0,"");
    // Group: normal shot, then two more with Shift.
    lefts=0; Key(17,false); Cursor.Position=a; Ev(2); Drag(a,b); Ev(4); Wait(200); Key(16,false);
    Cursor.Position=c1; Ev(2); Drag(c1,c2); Ev(4); Wait(200); Cursor.Position=b; Ev(2); Drag(b,a); Ev(4); Key(16,true); Key(17,true); Wait(400);
    var fl=Clipboard.GetFileDropList(); string sizes=""; foreach(string x in fl) using(Image im=Image.FromFile(x)) sizes+=im.Width+"x"+im.Height+" ";
    Check("Ctrl+Shift+drag groups three",sizes=="200x150 100x100 200x150 "&&lefts==0,sizes);
    string[] paths=new string[fl.Count]; fl.CopyTo(paths,0); Check("group paths as text",Clipboard.GetText()==string.Join(" ",paths),Clipboard.GetText());
    lefts=0; ctrls=0; shifts=0; Cursor.Position=a; Key(17,false); Key(16,false); Ev(2); Ev(4); Key(16,true); Key(17,true); Wait(100); Check("Ctrl+Shift+click reaches app",lefts==1&&ctrls==1&&shifts==1,lefts+"/"+ctrls+"/"+shifts);
    Key(17,false); Cursor.Position=a; Ev(2); Drag(a,b); Ev(4); Key(17,true); Wait(300); ShotCheck("next normal shot starts fresh"); Check("no old files left on clipboard",!Clipboard.ContainsFileDropList()&&!Clipboard.ContainsText(),"");
    f.Close(); Cursor.Position=home;
    if(txt!=null) Clipboard.SetText(txt); else if(img!=null) Clipboard.SetImage(img); else if(files!=null) Clipboard.SetFileDropList(files); else Clipboard.Clear();
    Console.WriteLine(fails==0?"ALL PASS":"FAILS: "+fails); return fails; }
}
