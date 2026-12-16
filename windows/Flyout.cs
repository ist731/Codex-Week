using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexWeek {
    internal static class Dates {
        internal static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");
        internal static string Local(DateTimeOffset t){return t.LocalDateTime.ToString("d MMMM 'в' HH:mm",Ru);}
    }
    internal static class Startup {
        const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name="CodexWeek";
        internal static bool Enabled {
            get {
                try {return (Registry.GetValue(@"HKEY_CURRENT_USER\"+Run,Name,"") as string)=="\""+Application.ExecutablePath+"\"";}
                catch{return false;}
            }
        }
        internal static void Toggle(){
            bool enabled=Enabled;
            using(var key=Registry.CurrentUser.CreateSubKey(Run)){
                if(enabled) key.DeleteValue(Name,false);
                else key.SetValue(Name,"\""+Application.ExecutablePath+"\"");
            }
        }
    }

    internal sealed class ActionButton:Button {
        internal bool Arrow,Primary;
        readonly Stopwatch elapsed=new Stopwatch();
        Timer animation;
        GraphicsPath refreshIcon;
        bool busy;
        internal bool Busy {
            set { if(busy!=value){busy=value;SyncAnimation();} }
        }
        internal bool Spinning { get {return elapsed.IsRunning;} }
        internal float Angle { get {return Spinning?(elapsed.ElapsedMilliseconds%900)*0.4f:0f;} }
        void SyncAnimation(){
            if(!Arrow || IsDisposed || Disposing)return;
            if(Visible && busy && Parent!=null && Parent.Visible){
                if(animation==null){
                    animation=new Timer{Interval=20};
                    animation.Tick+=delegate{Invalidate();};
                }
                if(!elapsed.IsRunning)elapsed.Restart();
                animation.Start();
            }else{
                if(animation!=null)animation.Stop();
                elapsed.Reset();
            }
            Invalidate();
        }
        protected override void OnVisibleChanged(EventArgs e){
            base.OnVisibleChanged(e);SyncAnimation();
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                if(animation!=null){animation.Dispose();animation=null;}
                if(refreshIcon!=null){refreshIcon.Dispose();refreshIcon=null;}
                if(elapsed!=null)elapsed.Reset();
            }
            base.Dispose(disposing);
        }
        void DrawArrow(Graphics g,int start,int side,Color ink){
            if(refreshIcon==null){
                refreshIcon=new GraphicsPath();
                using(var font=new Font("Segoe Fluent Icons",100,FontStyle.Regular,GraphicsUnit.Pixel))
                    refreshIcon.AddString("\uE72C",font.FontFamily,(int)FontStyle.Regular,100,Point.Empty,StringFormat.GenericTypographic);
            }
            var box=refreshIcon.GetBounds();
            float scale=side/Math.Max(1f,Math.Max(box.Width,box.Height));
            var state=g.Save();
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.TranslateTransform(start+side/2f,Height/2f);
            g.RotateTransform(Angle);
            g.ScaleTransform(scale,scale);
            g.TranslateTransform(-box.Left-box.Width/2f,-box.Top-box.Height/2f);
            using(var brush=new SolidBrush(ink))g.FillPath(brush,refreshIcon);
            g.Restore(state);
        }
        internal bool? SwitchState;
        internal float ScaleFactor;
        internal Color Ink,Fill,Highlight;
        bool over,down;
        internal ActionButton(string caption,Action action) {
            DoubleBuffered=true;Text=caption; AccessibleName=caption;
            TabStop=true; Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            Click+=delegate{action();};
        }
        protected override void OnMouseEnter(EventArgs e){over=true; Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){over=false;down=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnMouseDown(MouseEventArgs e){down=true;Invalidate();base.OnMouseDown(e);}
        protected override void OnMouseUp(MouseEventArgs e){down=false;Invalidate();base.OnMouseUp(e);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics; g.Clear(BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            bool hot=Enabled&&(over||Focused&&ShowFocusCues);
            Color bg=hot?Highlight:Fill;
            Color fg=Enabled?Ink:Color.FromArgb(139,139,139);
            if(Enabled && Primary){bg=hot?Color.FromArgb(191,224,255):Color.FromArgb(149,207,255);fg=Color.FromArgb(14,32,49);}
            using(var path=CodexWeek.Paint.Round(0,0,Width-1,Height-1,6*ScaleFactor))
            using(var brush=new SolidBrush(bg)){
                g.FillPath(brush,path);
                if(down) using(var dim=new SolidBrush(Color.FromArgb(32,0,0,0)))g.FillPath(dim,path);
            }
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine;
            Rectangle caption=ClientRectangle;
            if(Arrow || SwitchState.HasValue){
                int labelWidth=TextRenderer.MeasureText(g,Text,Font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;
                int glyph=CodexWeek.Paint.Px(Arrow?14:23,ScaleFactor);
                int gap=CodexWeek.Paint.Px(7,ScaleFactor);
                int start=(Width-labelWidth-glyph-gap)/2;
                if(Arrow){
                    DrawArrow(g,start,glyph,Spinning?Ink:fg);
                    caption=new Rectangle(start+glyph+gap-2,0,labelWidth+4,Height);
                }else{
                    DrawSwitch(g,start+labelWidth+gap,glyph,SwitchState.Value);
                    caption=new Rectangle(start-2,0,labelWidth+4,Height);
                }
            }
            TextRenderer.DrawText(g,Text,Font,caption,fg,flags);
        }
        void DrawSwitch(Graphics g,int x,int w,bool on){
            bool dark=BackColor.GetBrightness()<0.5f;
            int h=CodexWeek.Paint.Px(13,ScaleFactor);
            float y=(Height-h)/2f;
            Color accent=dark?Color.FromArgb(132,203,255):Color.FromArgb(0,102,180);
            Color muted=dark?Color.FromArgb(190,190,190):Color.FromArgb(105,105,105);
            using(var track=CodexWeek.Paint.Round(x,y,w,h,h/2f)){
                if(on){
                    using(var b=new SolidBrush(accent))g.FillPath(b,track);
                }else{
                    using(var p=new Pen(muted,Math.Max(1f,ScaleFactor)))g.DrawPath(p,track);
                }
            }
            float pad=2.3f*ScaleFactor;
            using(var b=new SolidBrush(on?(dark?Color.FromArgb(28,38,46):Color.White):muted))
                g.FillEllipse(b,x+(on?w-h:0)+pad,y+pad,h-2*pad,h-2*pad);
        }
    }

    internal sealed class Flyout:Form {
        internal event Action Reload,RequestReset,Commit,CancelReset,Quit;
        internal bool Expanded,Confirming,Busy,Writing,Preparing;
        internal Snapshot Data;
        internal string Error="",Notice="";
        internal DateTimeOffset Updated;
        internal readonly ActionButton RefreshButton,ResetButton,AcceptChoice,BackButton;
        readonly ActionButton startup,exit;
        float factor;
        bool isLight;
        Color ink,detail,edge;
        Font normal,strong,body;
        bool autoStart;
        int S(double n){return CodexWeek.Paint.Px(n,factor);}
        internal Flyout(bool? initialStartup=null){
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;TopMost=true;
            DoubleBuffered=true;Text="Лимиты Codex";KeyPreview=true;
            RefreshButton=Add("Обновить",delegate{Reload();}); RefreshButton.Arrow=true;
            ResetButton=Add("Сбросить лимиты…",delegate{RequestReset();});
            startup=Add("Запускать с Windows",delegate{
                try {Startup.Toggle();autoStart=Startup.Enabled; UpdateControls();}
                catch {MessageBox.Show(this,"Windows не удалось изменить автозапуск.","Codex Week");}
            });
            exit=Add("Выход",delegate{Quit();});
            BackButton=Add("Отмена",delegate{CancelReset();});
            AcceptChoice=Add("Использовать сброс",delegate{Commit();});AcceptChoice.Primary=true;
            autoStart=initialStartup??Startup.Enabled;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override void OnVisibleChanged(EventArgs e){
            base.OnVisibleChanged(e);
            if(RefreshButton!=null)RefreshButton.Busy=Busy && Visible && !Confirming;
        }
        protected override CreateParams CreateParams{
            get{var p=base.CreateParams;p.ExStyle|=0x80;return p;}
        }
        protected override void WndProc(ref Message m){
            if(m.Msg==0x21 && !Expanded){m.Result=new IntPtr(3);return;}
            base.WndProc(ref m);
        }
        ActionButton Add(string text,Action action){
            var b=new ActionButton(text,action);Controls.Add(b);return b;
        }
        void DropFonts(){
            if(normal!=null){normal.Dispose();strong.Dispose();body.Dispose();}
        }
        protected override void Dispose(bool disposing){
            if(disposing)DropFonts();base.Dispose(disposing);
        }
        int ExtraRows {get{return !Confirming && Data!=null && Data.Both?46:0;}}
        internal void LayoutAt(Rectangle anchor,Bar.Slot slot,bool light){
            SuspendLayout();
            bool rescale=factor!=slot.Scale || isLight!=light;
            if(rescale){
                factor=slot.Scale; isLight=light;
                BackColor=light?Color.FromArgb(250,250,250):Color.FromArgb(44,44,44);
                ink=light?Color.FromArgb(22,22,22):Color.FromArgb(249,249,249);
                edge=light?Color.FromArgb(204,204,204):Color.FromArgb(72,72,72);
                detail=light?Color.FromArgb(81,81,81):Color.FromArgb(202,202,202);
                var old=new[]{normal,strong,body};
                normal=new Font("Segoe UI",S(11.6),GraphicsUnit.Pixel);
                strong=new Font("Segoe UI Semibold",S(12.4),GraphicsUnit.Pixel);
                body=new Font("Segoe UI",S(12),GraphicsUnit.Pixel);
                foreach(ActionButton b in Controls){
                    b.ScaleFactor=factor; b.BackColor=BackColor;b.Font=body;b.Ink=ink;
                    b.Fill=light?Color.FromArgb(232,232,232):Color.FromArgb(63,63,63);
                    b.Highlight=light?Color.FromArgb(220,220,220):Color.FromArgb(78,78,78);
                }
                foreach(Font f in old) if(f!=null) f.Dispose();
            }
            int height=(Confirming?242:Expanded?258:122)+ExtraRows;
            if(!Confirming && Notice.Length>0) height+=38;
            int w=S(274),h=S(height);
            Rectangle screen=Screen.FromHandle(slot.Hwnd).Bounds;
            int x=Math.Max(screen.Left+S(6),Math.Min(screen.Right-w-S(6),anchor.Left+anchor.Width/2-w/2));
            int y=slot.Taskbar.Top>screen.Top+screen.Height/2?slot.Taskbar.Top-S(6)-h:slot.Taskbar.Bottom+S(6);
            bool resize=Width!=w || Height!=h;
            Bounds=new Rectangle(x,y,w,h);
            if(resize || rescale){
                Region prior=Region;
                using(var path=CodexWeek.Paint.Round(0,0,w,h,S(10))) Region=new Region(path);
                if(prior!=null)prior.Dispose();
            }
            int extra=(Notice.Length>0?38:0)+ExtraRows;
            int left=S(12),full=w-left*2;
            RefreshButton.Bounds=new Rectangle(left,S(76+extra),full,S(34));
            ResetButton.Bounds=new Rectangle(left,S(130+extra),full,S(34));
            startup.Bounds=new Rectangle(left,S(171+extra),full,S(34));
            exit.Bounds=new Rectangle(left,S(212+extra),full,S(34));
            BackButton.Bounds=new Rectangle(left,S(195),full,S(34));
            AcceptChoice.Bounds=new Rectangle(left,S(154),full,S(34));
            UpdateControls();
            ResumeLayout();
        }
        void UpdateControls(){
            RefreshButton.Visible=!Confirming;RefreshButton.Enabled=!Busy;
            RefreshButton.Busy=Busy && Visible && !Confirming;
            bool general=Expanded&&!Confirming;
            ResetButton.Visible=startup.Visible=exit.Visible=general;
            ResetButton.Enabled=!Busy && Data!=null && Data.CanReset;
            string count=Data!=null && Data.Available.HasValue?"  ·  Доступно "+Data.Available:"";
            ResetButton.Text=Preparing?"Проверяем…":Writing?"Сбрасываем…":"Сбросить лимиты"+count;
            ResetButton.AccessibleName=ResetButton.Text;
            if(startup.SwitchState!=autoStart){startup.SwitchState=autoStart;startup.Invalidate();}
            startup.AccessibleName="Запускать с Windows, "+(autoStart?"включено":"выключено");
            exit.Enabled=!Writing && !Preparing;
            AcceptChoice.Visible=BackButton.Visible=Confirming;
            AcceptChoice.Enabled=Confirming&&!Busy;
            Invalidate(false);
        }
        void Line(Graphics g,string value,Font f,Color color,int x,int y,int width,int h,bool wrap=false) {
            if(string.IsNullOrEmpty(value)) return;
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter;
            flags|=wrap?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g,value,f,new Rectangle(S(x),S(y),S(width),S(h)),color,flags);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(edge,1))
            using(var path=CodexWeek.Paint.Round(.5f,.5f,Width-1,Height-1,S(10)))g.DrawPath(pen,path);
            if(strong==null) return;
            Limit week=Data==null?null:Data.Weekly;
            Limit hours=Data==null?null:Data.FiveHour;
            if(Confirming && (week!=null || hours!=null)) {
                Line(g,"Сбросить лимиты Codex?",strong,ink,14,9,248,23);
                string summary=Data.Both?"5 часов · "+hours.Remaining+" %     Неделя · "+week.Remaining+" %":
                    week!=null?"Осталось "+week.Remaining+" % недельного лимита.":"Лимит на 5 часов · осталось "+hours.Remaining+" %";
                Line(g,summary,body,detail,14,34,248,20);
                string cost=Data.Available==1?"Вы потратите последний сброс.":"Вы потратите 1 сброс из "+Data.Available+".";
                Line(g,cost+" Codex восстановит все лимиты, которые можно сбросить.",body,ink,14,58,246,63,true);
                string expires=Data.Expires.HasValue?"Срок действия до "+Data.Expires.Value.LocalDateTime.ToString("d MMMM, HH:mm",Dates.Ru):"Отменить списание нельзя.";
                Line(g,expires,normal,detail,14,123,246,20);
                return;
            }
            int offset=ExtraRows;
            if(hours!=null){
                Line(g,"Лимит на 5 часов · осталось "+hours.Remaining+" %",strong,ink,14,8,248,20);
                if(hours.Reset.HasValue)Line(g,"Сброс "+Dates.Local(hours.Reset.Value),normal,detail,14,29,210,20);
            }
            if(week!=null){
                Line(g,"Недельный лимит · осталось "+week.Remaining+" %",strong,ink,14,8+offset,248,20);
                if(week.Reset.HasValue)Line(g,"Сброс "+Dates.Local(week.Reset.Value),normal,detail,14,29+offset,210,20);
            }
            if(week==null && hours==null){
                Line(g,"Лимиты Codex",strong,ink,14,8,248,20);
                Line(g,Busy?(Writing?"Идёт сброс лимитов…":"Получаем данные…"):Error,normal,detail,14,29,210,20);
            }
            string status=Busy?(Writing?"Сбрасываем…":Preparing?"Проверяем сбросы…":"Обновляем…"):
                (hours!=null || week!=null) && Error.Length>0?"Нет связи · данные на "+Updated.LocalDateTime.ToString("HH:mm"):
                hours!=null || week!=null?"Обновлено в "+Updated.LocalDateTime.ToString("HH:mm")+" · Codex":"";
            Line(g,status,normal,detail,14,47+offset,210,20);
            if(Notice.Length>0)Line(g,Notice,normal,ink,14,69+offset,246,36,true);
            if(Expanded){
                int more=(Notice.Length>0?38:0)+offset;
                using(var p=new Pen(edge))g.DrawLine(p,S(12),S(120+more),Width-S(12),S(120+more));
            }
        }
    }
}
