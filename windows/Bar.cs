using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace CodexWeek {
    static class Bar {
        [StructLayout(LayoutKind.Sequential)] internal struct Rect {
            public int L,T,R,B;
            public Rectangle Bounds { get {return Rectangle.FromLTRB(L,T,R,B);} }
        }
        [DllImport("user32.dll")] internal static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr root,IntPtr after,string cls,string title);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder s,int n);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect r);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int processId);
        [DllImport("user32.dll")] static extern bool EnumWindows(Enumerator visit,IntPtr lParam);
        delegate bool Enumerator(IntPtr hwnd,IntPtr data);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);
        internal static Rectangle Bounds(IntPtr window){
            Rect r;
            return window!=IntPtr.Zero && GetWindowRect(window,out r)?r.Bounds:Rectangle.Empty;
        }
        static bool Cloaked(IntPtr hwnd){
            int hidden=0;
            return DwmGetWindowAttribute(hwnd,14,out hidden,4)==0 && hidden!=0;
        }
        static string ClassName(IntPtr hwnd){
            StringBuilder name=new StringBuilder(160);
            GetClassName(hwnd,name,name.Capacity);
            return name.ToString();
        }
        public static void DpiAware(){
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch(EntryPointNotFoundException){SetProcessDPIAware();}
        }
        internal sealed class Slot {
            internal Rectangle Taskbar, Tray;
            internal List<Rectangle> Obstacles;
            internal int RightEdge(int width){
                return Obstacles==null?Edge:FreeEdge(Edge,Scale,Obstacles,width);
            }
            internal int Edge;
            internal IntPtr Hwnd;
            internal float Scale;
            internal bool Covered;
        }
        internal static Slot Locate(bool diagnostics){
            IntPtr task=FindWindow("Shell_TrayWnd",null);
            Rectangle bar=Bounds(task);
            if(task==IntPtr.Zero || !IsWindowVisible(task) || bar.Width<=bar.Height || bar.Height<16) return null;
            Rectangle screen=Screen.FromHandle(task).Bounds;
            Rectangle visible=Rectangle.Intersect(bar,screen);
            if(visible.Height<bar.Height*0.8) return null;
            Rectangle tray=Bounds(FindWindowEx(task,IntPtr.Zero,"TrayNotifyWnd",null));
            float scale=1;
            try{ scale=Math.Max(96u,GetDpiForWindow(task))/96f; } catch(EntryPointNotFoundException){}
            int edge=tray.IsEmpty ? bar.Right-(int)(280*scale) : tray.Left;
            IntPtr fg=GetForegroundWindow();
            bool covered=false;
            if(fg!=IntPtr.Zero && fg!=task && Bounds(fg).Contains(screen)){
                string kind=ClassName(fg);
                covered=kind!="Progman" && kind!="WorkerW" && kind!="Shell_SecondaryTrayWnd";
            }
            if(diagnostics) Console.WriteLine("Taskbar {0}, tray {1}, scale {2}, covered {3}",bar,tray,scale,covered);
            // Keep space for other small indicators floating over the same row.
            List<Rectangle> avoid=new List<Rectangle>();
            for(IntPtr child=FindWindowEx(task,IntPtr.Zero,null,null);child!=IntPtr.Zero;child=FindWindowEx(task,child,null,null)){
                if(!IsWindowVisible(child)) continue;
                int childPid;
                GetWindowThreadProcessId(child,out childPid);
                if(childPid==OurPid) continue;
                Rectangle r=Bounds(child);
                string kind=ClassName(child);
                if(diagnostics) Console.WriteLine(" child {0} {1}",kind,r);
                if(r.Width>4 && r.Width<bar.Width/3 && r.IntersectsWith(visible) &&
                   (kind=="WirelessBatteryWidget" || (r.Right<=edge && kind!="ReBarWindow32" && kind!="Start")))
                    avoid.Add(r);
            }
            EnumWindows(delegate(IntPtr h,IntPtr p){
                if(h==task || !IsWindowVisible(h)) return true;
                Rectangle r=Bounds(h);
                if(!r.IntersectsWith(visible) || r.Width<5 || r.Height<5 || r.Height>bar.Height*2 || Cloaked(h)) return true;
                int pid; GetWindowThreadProcessId(h,out pid);
                if(OurPid==pid) return true;
                string kind=ClassName(h);
                if(diagnostics) Console.WriteLine(" surface {0} {1}",kind,r);
                if(r.Width>bar.Width/3 || kind=="tooltips_class32" || kind=="#32768" ||
                   !r.Contains(r.Left,visible.Top+visible.Height/2)) return true;
                avoid.Add(r);
                return true;
            },IntPtr.Zero);
            edge=FreeEdge(edge,scale,avoid);
            return new Slot{Taskbar=visible,Tray=tray,Scale=scale,Edge=edge,Hwnd=task,Covered=covered,Obstacles=avoid};
        }
        static readonly int OurPid=System.Diagnostics.Process.GetCurrentProcess().Id;
        internal static int FreeEdge(int edge,float scale,List<Rectangle> avoid,int width=0){
            int margin=Math.Max(width,(int)(64*scale));
            avoid.Sort(delegate(Rectangle x,Rectangle y){return y.Right.CompareTo(x.Right);});
            foreach(Rectangle r in avoid)
                if(r.Left<edge && r.Right>edge-margin) edge=r.Left;
            return edge;
        }
    }
}
