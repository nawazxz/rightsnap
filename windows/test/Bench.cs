// Times how long each selection redraw takes. Build together with RightSnap.cs using /main:Bench.
using System; using System.Diagnostics; using System.Drawing; using System.Windows.Forms;
static class Bench {
  [STAThread] static void Main() {
    Native.SetProcessDpiAwarenessContext(new IntPtr(-4));
    for (int run = 0; run < 2; run++) {
      Stopwatch s = Stopwatch.StartNew(); Overlay o = new Overlay(); o.Show(); o.Update(); double open = s.Elapsed.TotalMilliseconds;
      double sum = 0, max = 0; int n = 150;
      for (int i = 1; i <= n; i++) { s.Restart(); o.SetSelection(new Rectangle(100, 60, i * 11, i * 6)); double t = s.Elapsed.TotalMilliseconds; sum += t; max = Math.Max(max, t); }
      o.Close(); o.Dispose();
      Console.WriteLine("open " + open.ToString("0") + "ms, redraw avg " + (sum / n).ToString("0.00") + "ms max " + max.ToString("0.0") + "ms");
    }
  }
}
