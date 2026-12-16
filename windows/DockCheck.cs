using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Threading;
using System.Text;
using CodexWeek;

class DockCheck {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder s,int n);
    static string Kind(IntPtr hwnd){
        var s=new StringBuilder(128);GetClassName(hwnd,s,s.Capacity);return s.ToString();
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    static int Main(string[] args){
        Bar.DpiAware();
        IntPtr host=FindWindow("Shell_TrayWnd",null);
        IntPtr widget=FindWindowEx(host,IntPtr.Zero,null,"Codex Week");
        if(widget==IntPtr.Zero){Console.WriteLine("No child");Bar.Locate(true);return 1;}
        int pid; GetWindowThreadProcessId(widget,out pid);
        if(Process.GetProcessById(pid).ProcessName!="CodexWeek")return 2;
        int count=0,hidden=0,miss=0,switches=0,outside=0;
        var foreground=GetForegroundWindow();
        IntPtr last=widget;
        var clock=Stopwatch.StartNew();
        do {
            if(!IsWindowVisible(widget)||GetParent(widget)!=host)hidden++;
            var r=Bar.Bounds(widget);
            if(!Bar.Bounds(host).Contains(r))outside++;
            var hit=WindowFromPoint(new Point(r.Left+20,r.Top+r.Height/2));
            if(hit!=widget)miss++;
            if(hit!=last){
                if(count<100000 && miss<200)Console.WriteLine("{0}ms: hit {1} {2}",clock.ElapsedMilliseconds,hit==widget?"meter":Kind(hit),Bar.Bounds(hit));
                last=hit;
            }
            var next=GetForegroundWindow();
            if(next!=foreground){switches++;foreground=next;}
            count++;Thread.Sleep(16);
        }while(clock.ElapsedMilliseconds<int.Parse(args[0]));
        Console.WriteLine("Taskbar child PID {0} {1}, samples {2}, hidden {3}, hit-test misses {4}, outside {5}, foreground changes {6}",pid,Bar.Bounds(widget),count,hidden,miss,outside,switches);
        return hidden+outside+miss==0?0:3;
    }
}
