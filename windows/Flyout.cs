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

    internal sealed class Appearance {
        const string Key=@"HKEY_CURRENT_USER\Software\CodexWeek";
        internal bool Hours=true,Week=true,Credits,Compact,Activity;
        // Bit 8 belonged to the old separator. Reusing it would opt existing users in.
        internal int Mask {get{return (Hours?1:0)|(Week?2:0)|(Credits?4:0)|(Compact?16:0)|(Activity?32:0);}}
        internal static Appearance Decode(int mask){
            if(mask<0 || mask>63)return new Appearance();
            return new Appearance {Hours=(mask&1)!=0,Week=(mask&2)!=0,Credits=(mask&4)!=0,Compact=(mask&16)!=0,Activity=(mask&32)!=0};
        }
        internal static Appearance Load(){
            try {return Decode((int)Registry.GetValue(Key,"Appearance",3));}
            catch{return new Appearance();}
        }
        internal bool Save(){
            try {Registry.SetValue(Key,"Appearance",Mask,RegistryValueKind.DWord);return true;}
            catch{return false;}
        }
    }

    internal sealed class ActionButton:Button {
        internal bool Arrow,Primary,Gear,Setting;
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
                    refreshIcon.AddString(Gear?"\uE713":"\uE72C",font.FontFamily,(int)FontStyle.Regular,100,Point.Empty,StringFormat.GenericTypographic);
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
            if(Gear){
                int side=CodexWeek.Paint.Px(15,ScaleFactor);
                DrawArrow(g,(Width-side)/2,side,fg);return;
            }
            if(Setting){
                int pad=CodexWeek.Paint.Px(12,ScaleFactor),side=CodexWeek.Paint.Px(23,ScaleFactor);
                DrawSwitch(g,Width-pad-side,side,SwitchState==true);
                caption=new Rectangle(pad,0,Width-3*pad-side,Height);
                flags&=~TextFormatFlags.HorizontalCenter;
            }else if(Arrow || SwitchState.HasValue){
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
        internal Appearance Options=new Appearance();
        internal bool Configuring;
        internal event Action<bool> SettingsChanged;
        internal readonly ActionButton Settings,Done;
        internal readonly ActivityView Activity=new ActivityView();
        internal readonly ActionButton[] Choices;
        internal Limit Hours {get{return Data!=null && Options.Hours?Data.FiveHour:null;}}
        internal Limit Week {get{return Data!=null && Options.Week?Data.Weekly:null;}}
        internal string Balance {get{return Data!=null && Options.Credits?Data.Balance:null;}}
        internal void Configure(bool open){
            Configuring=open;
            if(SettingsChanged!=null)SettingsChanged(false);
            if(open)Choices[0].Focus();else Settings.Focus();
        }
        ActionButton Choice(string title,Action toggle){
            var b=Add(title,delegate{toggle();if(SettingsChanged!=null)SettingsChanged(true);});
            b.Setting=true;
            return b;
        }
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
            RefreshButton=Add("Обновить данные",delegate{Reload();}); RefreshButton.Arrow=true;
            ResetButton=Add("Сбросить лимиты…",delegate{RequestReset();});
            startup=Add("Запускать с Windows",delegate{
                try {Startup.Toggle();autoStart=Startup.Enabled; UpdateControls();}
                catch {MessageBox.Show(this,"Windows не удалось изменить автозапуск.","Codex Week");}
            });
            Settings=Add("Настройки",delegate{Configure(true);});Settings.Gear=true;
            Choices=new[]{
                Choice("Лимит на 5 часов",delegate{Options.Hours=!Options.Hours;}),
                Choice("Недельный лимит",delegate{Options.Week=!Options.Week;}),
                Choice("Баланс кредитов",delegate{Options.Credits=!Options.Credits;}),
                Choice("Компактные кнопки",delegate{Options.Compact=!Options.Compact;}),
                Choice("Активность токенов",delegate{Options.Activity=!Options.Activity;})
            };
            Done=Add("Готово",delegate{Configure(false);});
            exit=Add("Выход",delegate{Quit();});
            BackButton=Add("Отмена",delegate{CancelReset();});
            AcceptChoice=Add("Использовать сброс",delegate{Commit();});AcceptChoice.Primary=true;
            autoStart=initialStartup??Startup.Enabled;
            Controls.Add(Activity);
            Activity.Resized+=delegate{if(SettingsChanged!=null)SettingsChanged(false);};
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
        bool Cards {get{return Expanded && !Confirming && (Hours!=null||Week!=null);}}
        int ExtraRows {get{return (Hours!=null && Week!=null?46:0)+(Balance!=null && (Hours!=null || Week!=null)?24:0);}}
        int ButtonHeight {get{return Options.Compact?27:34;}}
        int Gap {get{return Options.Compact?4:7;}}
        internal bool ShowActivity{get{return Options.Activity && Expanded && !Confirming && !Configuring;}}
        int ContentWidth {get{return ShowActivity?ActivityView.CardWidth:250;}}
        int ContentBottom {get{return (Cards?88:Balance!=null || ShowActivity?12:36)+(Balance!=null?44:0);}}
        int RefreshTop {get{return (Expanded?ContentBottom+25:76+ExtraRows)+(Notice.Length>0?38:0)+(ShowActivity?Activity.PanelHeight:0);}}
        internal void LayoutAt(Rectangle anchor,Bar.Slot slot,bool light){
            SuspendLayout();
            Activity.HasFiveHour=Hours!=null;
            Activity.Reduce=0;
            float scale=slot.Scale;
            if(ShowActivity){
                float room=(Screen.FromHandle(slot.Hwnd).Bounds.Height-slot.Taskbar.Height-12*scale)/scale;
                if(RefreshTop+4*ButtonHeight+3*Gap+12>room)Activity.Reduce=4;
                scale=Math.Min(scale,Math.Max(0.65f,room*scale/(RefreshTop+4*ButtonHeight+3*Gap+12)));
            }
            bool rescale=factor!=scale || isLight!=light;
            if(rescale){
                factor=scale; isLight=light;
                BackColor=light?Color.FromArgb(250,250,250):Color.FromArgb(44,44,44);
                ink=light?Color.FromArgb(22,22,22):Color.FromArgb(249,249,249);
                edge=light?Color.FromArgb(204,204,204):Color.FromArgb(72,72,72);
                detail=light?Color.FromArgb(81,81,81):Color.FromArgb(202,202,202);
                var old=new[]{normal,strong,body};
                normal=new Font("Segoe UI",S(11.6),GraphicsUnit.Pixel);
                strong=new Font("Segoe UI Semibold",S(12.4),GraphicsUnit.Pixel);
                body=new Font("Segoe UI",S(12),GraphicsUnit.Pixel);
                foreach(Control control in Controls){
                    var b=control as ActionButton;
                    if(b==null)continue;
                    b.ScaleFactor=factor; b.BackColor=BackColor;b.Font=body;b.Ink=ink;
                    b.Fill=light?Color.FromArgb(232,232,232):Color.FromArgb(63,63,63);
                    b.Highlight=light?Color.FromArgb(220,220,220):Color.FromArgb(78,78,78);
                }
                foreach(Font f in old) if(f!=null) f.Dispose();
            }
            int step=ButtonHeight+Gap;
            int resetTop=RefreshTop+ButtonHeight+Gap;
            int height=Configuring?38+Choices.Length*step+ButtonHeight+12:Confirming?242:
                (Expanded?resetTop+2*step:RefreshTop)+ButtonHeight+12;
            int w=S(ContentWidth+24),h=S(height);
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
            int left=S(12),full=w-left*2,bh=S(ButtonHeight);
            Activity.Bounds=new Rectangle(left,S(ContentBottom),full,S(Activity.PanelHeight-8));
            Activity.Visible=ShowActivity;
            Activity.Theme(factor,BackColor,ink,detail);
            RefreshButton.Bounds=new Rectangle(left,S(RefreshTop),full,bh);
            ResetButton.Bounds=new Rectangle(left,S(resetTop),full,bh);
            startup.Bounds=new Rectangle(left,S(resetTop+step),full-bh-S(Gap),bh);
            Settings.Bounds=new Rectangle(w-left-bh,startup.Top,bh,bh);
            exit.Bounds=new Rectangle(left,S(resetTop+2*step),full,bh);
            for(int i=0;i<Choices.Length;i++)Choices[i].Bounds=new Rectangle(left,S(38+i*step),full,bh);
            Done.Bounds=new Rectangle(left,S(38+Choices.Length*step),full,bh);
            BackButton.Bounds=new Rectangle(left,S(195),full,S(34));
            AcceptChoice.Bounds=new Rectangle(left,S(154),full,S(34));
            UpdateControls();
            ResumeLayout();
        }
        void UpdateControls(){
            RefreshButton.Visible=!Confirming && !Configuring;RefreshButton.Enabled=!Busy;
            RefreshButton.Busy=Busy && Visible && !Confirming;
            bool general=Expanded && !Confirming && !Configuring;
            ResetButton.Visible=startup.Visible=Settings.Visible=exit.Visible=general;
            Settings.Enabled=!Preparing && !Writing;
            Done.Visible=Configuring;
            for(int i=0;i<Choices.Length;i++){
                var button=Choices[i];
                button.Visible=Configuring;
                bool on=(Options.Mask & (1<<(i<3?i:i+1)))!=0;
                if(button.SwitchState!=on){button.SwitchState=on;button.Invalidate();}
                button.AccessibleName=button.Text+(on?", включено":", выключено");
            }
            ResetButton.Enabled=!Busy && Data!=null && Data.CanReset;
            string count=Data!=null && Data.Available.HasValue?"  •  Доступно "+Data.Available:"";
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
        void Card(Graphics g,Limit value,string title,int x,int w){
            var bg=isLight?Color.FromArgb(235,236,238):Color.FromArgb(57,57,59);
            var accent=value.Remaining<=20?(isLight?Color.FromArgb(190,36,32):Color.FromArgb(255,112,106)):
                title=="Неделя"?ink:(isLight?Color.FromArgb(0,104,197):Color.FromArgb(119,194,255));
            using(var p=CodexWeek.Paint.Round(S(x),S(12),S(w),S(68),S(8)))
            using(var b=new SolidBrush(bg))g.FillPath(b,p);
            Line(g,title,strong,ink,x+12,20,w-56,16);
            TextRenderer.DrawText(g,value.Remaining+"%",strong,new Rectangle(S(x+w-52),S(20),S(40),S(16)),accent,TextFormatFlags.NoPadding|TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            using(var p=CodexWeek.Paint.Round(S(x+12),S(44),S(w-24),S(4),S(2)))
            using(var b=new SolidBrush(isLight?Color.FromArgb(206,210,215):Color.FromArgb(83,83,86)))g.FillPath(b,p);
            if(value.Remaining>0)using(var p=CodexWeek.Paint.Round(S(x+12),S(44),S(Math.Max(4,(w-24)*value.Remaining/100.0)),S(4),S(2)))
            using(var b=new SolidBrush(accent))g.FillPath(b,p);
            if(value.Reset.HasValue)Line(g,value.Reset.Value.LocalDateTime.ToString("d MMM · HH:mm",Dates.Ru),normal,detail,x+12,56,w-24,16);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(edge,1))
            using(var path=CodexWeek.Paint.Round(.5f,.5f,Width-1,Height-1,S(10)))g.DrawPath(pen,path);
            if(strong==null) return;
            if(Configuring){
                Line(g,"Настройки",strong,ink,14,9,248,20);
                return;
            }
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
            hours=Hours;week=Week;
            int offset=hours!=null && week!=null?46:0;
            if(Cards){
                int half=(ContentWidth-8)/2;
                if(hours!=null)Card(g,hours,"5 часов",12,week==null?ContentWidth:half);
                if(week!=null)Card(g,week,"Неделя",hours==null?12:20+half,hours==null?ContentWidth:half);
                offset=18;
            }else if(hours!=null){
                Line(g,"Лимит на 5 часов · осталось "+hours.Remaining+" %",strong,ink,14,8,248,20);
                if(hours.Reset.HasValue)Line(g,"Сброс "+Dates.Local(hours.Reset.Value),normal,detail,14,29,210,20);
            }
            if(!Cards && week!=null){
                Line(g,"Недельный лимит · осталось "+week.Remaining+" %",strong,ink,14,8+offset,248,20);
                if(week.Reset.HasValue)Line(g,"Сброс "+Dates.Local(week.Reset.Value),normal,detail,14,29+offset,210,20);
            }
            if(Balance!=null && Expanded){
                int top=Cards?88:12;
                using(var p=CodexWeek.Paint.Round(S(12),S(top),S(ContentWidth),S(36),S(8)))
                using(var fill=new SolidBrush(isLight?Color.FromArgb(235,236,238):Color.FromArgb(57,57,59))) g.FillPath(fill,p);
                Line(g,"Кредиты",strong,ink,24,top+8,92,20);
                TextRenderer.DrawText(g,Balance,strong,new Rectangle(S(104),S(top+8),S(ContentWidth-104),S(20)),ink,
                    TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.Right|TextFormatFlags.SingleLine);
            }else if(Balance!=null){
                int top=hours!=null || week!=null?52+offset:8;
                Line(g,"Кредиты · "+Balance,strong,ink,14,top,248,20);
            }else if(week==null && hours==null && !ShowActivity){
                Line(g,"Лимиты Codex",strong,ink,14,8,248,20);
                if(!Expanded)Line(g,Busy?(Writing?"Идёт сброс лимитов…":"Получаем данные…"):Error,normal,detail,14,29,210,20);
            }
            offset=ExtraRows;
            bool any=hours!=null || week!=null || Balance!=null;
            string status=Busy?(Writing?"Сбрасываем…":Preparing?"Проверяем сбросы…":"Обновляем…"):
                any && Error.Length>0?"Нет связи · данные на "+Updated.LocalDateTime.ToString("HH:mm"):
                Error.Length>0?(Expanded?Error:""):Data!=null?"Обновлено в "+Updated.LocalDateTime.ToString("HH:mm"):"";
            if(Expanded){
                if(Notice.Length>0)Line(g,Notice,normal,ink,14,RefreshTop-64,246,36,true);
                TextRenderer.DrawText(g,status,normal,new Rectangle(S(12),S(RefreshTop-25),S(ContentWidth),S(21)),detail,
                    TextFormatFlags.NoPadding|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            }else{
                Line(g,status,normal,detail,14,47+offset,210,20);
                if(Notice.Length>0)Line(g,Notice,normal,ink,14,69+offset,246,36,true);
            }
        }
    }
}
