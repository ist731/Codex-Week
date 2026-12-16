using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexWeek {
    static class Paint {
        internal static int Px(double dip,float scale) {return (int)Math.Round(dip*scale,MidpointRounding.AwayFromZero);}
        internal static bool Light(){
            if(SystemInformation.HighContrast) return SystemColors.Window.GetBrightness()>0.5;
            try {
                object v=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",0);
                return Convert.ToInt32(v)==1;
            } catch{return false;}
        }
        internal static Bitmap Surface(int w,int h) {return new Bitmap(w,h,PixelFormat.Format32bppPArgb);}
        internal static GraphicsPath Round(float x,float y,float width,float height,float r) {
            var path=new GraphicsPath();
            float d=2*r;
            path.AddArc(x,y,d,d,180,90);
            path.AddArc(x+width-d,y,d,d,270,90);
            path.AddArc(x+width-d,y+height-d,d,d,0,90);
            path.AddArc(x,y+height-d,d,d,90,90);
            path.CloseFigure(); return path;
        }
        internal static void Mark(Graphics g, float x,float y, float side,Color ink) {
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.TranslateTransform(x,y); g.ScaleTransform(side/20f,side/20f);
            using(var pen=new Pen(ink,1.52f))
            using(var outline=Round(.85f,1.55f,18.3f,16.9f,4.7f)){
                pen.StartCap=pen.EndCap=LineCap.Round;
                pen.LineJoin=LineJoin.Round;
                g.DrawPath(pen,outline);
                g.DrawLines(pen,new[]{new PointF(5.2f,6.6f),new PointF(8.45f,9.9f),new PointF(5.2f,13.2f)});
                g.DrawLine(pen,10.65f,13.15f,14.95f,13.15f);
            }
            g.Restore(state);
        }
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateFont(int h,int w,int esc,int angle,int weight,uint italic,uint underline,uint strike,uint cs,uint outp,uint clipp,uint quality,uint pitch,string name);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern bool GetTextExtentPoint32(IntPtr dc,string s,int n,out Size size);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] static extern bool TextOut(IntPtr dc,int x,int y,string text,int len);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern int SetTextColor(IntPtr dc,int color);
        [DllImport("gdi32.dll")] static extern int SetBkColor(IntPtr dc,int color);
        // Use the system's grayscale GDI rasterizer and composite its coverage
        // as alpha. Subpixel ClearType is unsuitable for a transparent window.
        static Bitmap Label(string text,Color color,float scale) {
            int height=Px(12.8,scale);
            Size extent;
            using(var mask=new Bitmap(Math.Max(6,text.Length+2)*height,3*height,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(mask)){
                    g.Clear(Color.Black);
                    IntPtr dc=g.GetHdc();
                    IntPtr font=CreateFont(-height,0,0,0,400,0,0,0,1,0,0,4,0,"Segoe UI Variable Text");
                    IntPtr old=SelectObject(dc,font);
                    try{
                        SetBkColor(dc,0);SetTextColor(dc,0xffffff);
                        GetTextExtentPoint32(dc,text,text.Length,out extent);
                        TextOut(dc,0,0,text,text.Length);
                    }finally{SelectObject(dc,old);DeleteObject(font);g.ReleaseHdc(dc);}
                }
                var glyphs=Surface(Math.Max(1,extent.Width),Math.Max(1,extent.Height));
                for(int y=0;y<extent.Height;y++) for(int x=0;x<extent.Width;x++){
                    int alpha=mask.GetPixel(x,y).G;
                    if(alpha!=0)glyphs.SetPixel(x,y,Color.FromArgb(alpha,color));
                }
                return glyphs;
            }
        }
        static int InkBottom(Bitmap glyph){
            for(int y=glyph.Height-1;y>=0;y--)
                for(int x=0;x<glyph.Width;x++)
                    if(glyph.GetPixel(x,y).A>0)return y;
            return glyph.Height-1;
        }
        internal static Bitmap Meter(float scale,int? value,bool light,bool hover,int? fiveHour=null,string balance=null) {
            Color ink=light?Color.FromArgb(25,25,26):Color.White;
            Color low=light?Color.FromArgb(198,24,32):Color.FromArgb(255,90,90);
            bool both=fiveHour.HasValue && value.HasValue;
            bool withCredits=balance!=null && (value.HasValue || fiveHour.HasValue);
            int size=Px(16,scale),pad=Px(8,scale),gap=value.HasValue||fiveHour.HasValue||balance!=null?Px(4,scale):0,h=Px(40,scale);
            using(var hours=fiveHour.HasValue?Label(fiveHour.Value+"%",fiveHour<=20?low:ink,scale):null)
            using(var slash=both||withCredits?Label("/",light?Color.FromArgb(92,92,92):Color.FromArgb(193,193,193),scale):null)
            using(var amount=balance!=null?Label(balance+" кр.",ink,scale):null)
            using(var week=value.HasValue?Label(value.Value+"%",value<=20?low:ink,scale):null) {
                int width=(hours==null?0:hours.Width)+(week==null?0:week.Width)+(both?slash.Width+2*gap:0);
                if(amount!=null)width+=amount.Width+(withCredits?slash.Width+2*gap:0);
                var b=Surface(2*pad+size+gap+width,h);
                using(var g=Graphics.FromImage(b)){
                    // Alpha one gives the spaces between glyphs a mouse target.
                    g.Clear(Color.FromArgb(1,0,0,0));
                    if(hover){
                        g.SmoothingMode=SmoothingMode.None;
                        g.CompositingMode=CompositingMode.SourceCopy;
                        int radius=Px(4,scale);
                        using(var brush=new SolidBrush(Color.FromArgb(light?15:26,ink))){
                            g.FillRectangle(brush,0,radius,b.Width,h-2*radius);
                            for(int row=0;row<radius;row++){
                                int inset=radius-(int)Math.Sqrt(row*(2*radius-row));
                                g.FillRectangle(brush,inset,row,b.Width-2*inset,1);
                                g.FillRectangle(brush,inset,h-1-row,b.Width-2*inset,1);
                            }
                        }
                        g.CompositingMode=CompositingMode.SourceOver;
                    }
                    Mark(g,pad,(h-size)/2,size,ink);
                    int x=pad+size+gap;
                    foreach(var part in new[]{hours,both?slash:null,week,withCredits?slash:null,amount}){
                        if(part==null)continue;
                        int top=(h-part.Height)/2-1;
                        // GDI gives the slash a descender. Align actual ink, not font metrics.
                        if(part==slash)
                            top+=Math.Max(hours==null?0:InkBottom(hours),week==null?0:InkBottom(week))-InkBottom(slash);
                        g.DrawImageUnscaled(part,x,top);
                        x+=part.Width+gap;
                    }
                }
                return b;
            }
        }
        internal static Bitmap Logo(int size){
            Bitmap bmp=Surface(size,size);
            using(var g=Graphics.FromImage(bmp)) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var path=Round(0,0,size-1,size-1,size*.25f))
                using(var brush=new LinearGradientBrush(new Rectangle(0,0,size,size),Color.FromArgb(57,63,79),Color.FromArgb(17,21,30),70f)){
                    g.FillPath(brush,path);
                }
                Mark(g,size*.16f,size*.16f,size*.68f,Color.White);
                using(var brush=new SolidBrush(Color.FromArgb(255,75,77))) g.FillEllipse(brush,size*.69f,size*.66f,size*.21f,size*.21f);
            }
            return bmp;
        }
    }
}
