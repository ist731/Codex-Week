using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodexWeek {
    // Our own HWND is a child of the taskbar, so Explorer raises the two together.
    // We never subclass Explorer or change its styles, size, or position.
    internal sealed class Layer:NativeWindow,IDisposable {
        [StructLayout(LayoutKind.Sequential, Pack=1)] struct Blend {
            internal byte Op,Flags,Alpha,Format;
        }
        [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr dst,ref Point point,ref Size size,IntPtr src,ref Point origin,int key,ref Blend blend,int flags);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd,ref Point p);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int cmd);
        [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref Tracking tracking);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point pt);
        [StructLayout(LayoutKind.Sequential)] struct Tracking {
            public int Size,Flags;
            public IntPtr Window;
            public int Time;
        }
        internal event Action PointerChanged,Clicked,VisibleChanged,HandleDestroyed,LocationChanged;
        internal Rectangle Bounds {get{return Bar.Bounds(Handle);}}
        internal int Right {get{return Bounds.Right;}}
        internal int Width {get{return Bounds.Width;}}
        internal bool Visible {get{return Handle!=IntPtr.Zero && IsWindowVisible(Handle);}}
        internal bool HitTest(Point pt){return Bounds.Contains(pt) && Handle!=IntPtr.Zero && WindowFromPoint(pt)==Handle;}
        bool tracking,pressed,docked;
        IntPtr host;
        internal bool AttachedTo(IntPtr bar){
            return docked && bar!=IntPtr.Zero && Handle!=IntPtr.Zero && GetParent(Handle)==bar;
        }
        internal void Hide(){if(Visible)ShowWindow(Handle,0);}
        public void Dispose(){if(Handle!=IntPtr.Zero)DestroyHandle();}
        protected override void WndProc(ref Message m){
            switch(m.Msg){
                case 0x21: m.Result=new IntPtr(3);return; // MA_NOACTIVATE
                case 0x20: Cursor.Current=Cursors.Hand;m.Result=new IntPtr(1);return;
                case 0x200:
                    if(!tracking){
                        var t=new Tracking{Size=Marshal.SizeOf(typeof(Tracking)),Flags=2,Window=Handle};
                        tracking=TrackMouseEvent(ref t);
                        if(PointerChanged!=null)PointerChanged();
                    }
                    return;
                case 0x2a3:
                    tracking=false;pressed=false;
                    if(PointerChanged!=null)PointerChanged();
                    return;
                case 0x201:case 0x204:pressed=true;return;
                case 0x202:case 0x205:
                    bool click=pressed;pressed=false;
                    if(click && Clicked!=null)Clicked();
                    return;
                case 0x7b:return; // no system context menu
                case 0x18:if(VisibleChanged!=null)VisibleChanged();break;
                case 0x02:if(HandleDestroyed!=null)HandleDestroyed();break;
                case 0x03:if(LocationChanged!=null)LocationChanged();break;
            }
            base.WndProc(ref m);
        }
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint relation);
        internal void EnsureOrder(IntPtr bar){
            if(!Visible || bar==IntPtr.Zero)return;
            if(docked){
                // Another taskbar widget may also be at the top. Only react to
                // siblings that overlap us to avoid fighting over the Z order.
                var target=Bounds;
                IntPtr prev=Handle;
                for(int i=0;i<32;i++){
                    prev=GetWindow(prev,3);
                    if(prev==IntPtr.Zero)break;
                    if(IsWindowVisible(prev) && Bar.Bounds(prev).IntersectsWith(target)){
                        SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x13);break;
                    }
                }
                return;
            }
            // Fallback for environments where attaching to Explorer is prohibited.
            IntPtr h=Handle;
            for(int i=0;i<80;i++){
                h=GetWindow(h,3); // GW_HWNDPREV
                if(h==IntPtr.Zero)break;
                if(h==bar){SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x13);break;}
            }
        }
        int? lastValue,lastFiveHour;
        string lastBalance;
        bool lastLight,lastHover;
        float lastScale;
        // Only submit a new surface when something visible actually changes.
        internal bool Display(Bar.Slot slot,int? value,bool light,bool hover,int? fiveHour=null,string balance=null){
            var rect=Bounds;
            if(Visible && host==slot.Hwnd && lastScale==slot.Scale && lastValue==value && lastFiveHour==fiveHour && lastBalance==balance && lastLight==light &&
               lastHover==hover && rect.Left==Math.Max(slot.Taskbar.Left,slot.RightEdge(rect.Width)-rect.Width) &&
               rect.Top==slot.Taskbar.Top+(slot.Taskbar.Height-rect.Height)/2) return false;
            using(var bitmap=CodexWeek.Paint.Meter(slot.Scale,value,light,hover,fiveHour,balance)){
                int left=Math.Max(slot.Taskbar.Left,slot.RightEdge(bitmap.Width)-bitmap.Width);
                int y=slot.Taskbar.Top+(slot.Taskbar.Height-bitmap.Height)/2;
                Point pos=new Point(left,y);
                if(Handle==IntPtr.Zero || host!=slot.Hwnd || !IsWindow(Handle) || (docked && !AttachedTo(slot.Hwnd))){
                    if(Handle!=IntPtr.Zero)DestroyHandle();
                    host=slot.Hwnd;
                    CreateSurface(host!=IntPtr.Zero,pos,bitmap.Size);
                }
                try {Place(bitmap,pos);}
                catch(System.ComponentModel.Win32Exception){
                    if(!docked)throw;
                    DestroyHandle();
                    CreateSurface(false,pos,bitmap.Size);
                    Place(bitmap,pos);
                }
            }
            lastScale=slot.Scale;lastValue=value;lastFiveHour=fiveHour;lastBalance=balance;lastLight=light;lastHover=hover;
            return true;
        }
        void CreateSurface(bool child,Point pos,Size size){
            tracking=false;pressed=false;
            Point p=pos;
            docked=child && ScreenToClient(host,ref p);
            try{
                CreateHandle(new CreateParams{
                    Caption="Codex Week",Parent=docked?host:IntPtr.Zero,
                    Style=docked?0x44000000:unchecked((int)0x80000000),
                    ExStyle=0x08080000|(docked?4:0x88),
                    X=p.X,Y=p.Y,Height=size.Height,Width=size.Width
                });
            }catch(System.ComponentModel.Win32Exception){
                if(!docked)throw;
                CreateSurface(false,pos,size);
            }
        }
        void Place(Bitmap bitmap,Point pos){
            var size=bitmap.Size;
            var origin=Point.Empty;
            var mix=new Blend{Alpha=255,Format=1};
            Point dest=pos;
            if(docked)ScreenToClient(host,ref dest);
            IntPtr dc=CreateCompatibleDC(IntPtr.Zero);
            IntPtr dib=bitmap.GetHbitmap(Color.FromArgb(0));
            IntPtr prior=SelectObject(dc,dib);
            try {
                if(!UpdateLayeredWindow(Handle,IntPtr.Zero,ref dest,ref size,dc,ref origin,0,ref mix,2))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            } finally{
                SelectObject(dc,prior);DeleteObject(dib);DeleteDC(dc);
            }
            if(!Visible)SetWindowPos(Handle,docked?IntPtr.Zero:new IntPtr(-1),dest.X,dest.Y,size.Width,size.Height,0x50);
        }
    }
}
