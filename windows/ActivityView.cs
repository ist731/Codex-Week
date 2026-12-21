using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using System.Collections.Generic;

namespace CodexWeek {
    internal static class WidgetStyle {
        internal const int Button=32;
        internal static Font Caption(float scale){return new Font("Segoe UI",11*scale,GraphicsUnit.Pixel);}
        internal static Font Body(float scale){return new Font("Segoe UI",12*scale,GraphicsUnit.Pixel);}
        internal static Font Heading(float scale){return new Font("Segoe UI Semibold",13*scale,GraphicsUnit.Pixel);}
        internal static readonly Color Background=Color.FromArgb(13,17,23);
        internal static readonly Color Card=Color.FromArgb(22,27,34);
        internal static readonly Color Control=Color.FromArgb(40,46,54);
        internal static readonly Color Hover=Color.FromArgb(61,68,77);
        internal static readonly Color[] LightActivity={
            Color.FromArgb(239,242,245),Color.FromArgb(183,231,196),Color.FromArgb(117,210,143),
            Color.FromArgb(53,180,89),Color.FromArgb(22,132,60)
        };
        internal static readonly Color[] DarkActivity={
            Control,Color.FromArgb(3,58,22),Color.FromArgb(25,108,46),Color.FromArgb(46,160,67),Color.FromArgb(86,211,100)
        };
    }
    internal sealed class ActivityPage {
        internal readonly int Mode,Columns,Rows;
        internal readonly DateTime Start,End;
        internal readonly DateTime[] Edges;
        internal readonly Usage[] Cells;
        internal readonly UsageBook Book;
        internal static DateTime Monday(DateTime d){return d.Date.AddDays(-((int)d.DayOfWeek+6)%7);}
        internal static DateTime Floor(DateTime t,int m){
            if(m==0)return t.Date.AddHours(t.Hour);
            if(m==1)return t.Date;
            if(m==2)return Monday(t);
            return new DateTime(t.Year,m==3?t.Month:1,1);
        }
        internal static DateTime Step(DateTime t,int m,int n){
            if(m==0)return t.AddHours(n);
            if(m<3)return t.AddDays(n*(m==1?1:7));
            return m==3?t.AddMonths(n):t.AddYears(n);
        }
        internal ActivityPage(UsageBook book,int mode,DateTime anchor){
            Book=book;Mode=mode;
            Columns=new[]{12,14,13,12}[mode];
            int count=new[]{24,0,52,12}[mode];
            Start=mode==0?anchor.Date:mode==1?new DateTime(anchor.Year,anchor.Month,1).AddMonths(-2):
                mode==2?Monday(new DateTime(anchor.Year,1,4)):new DateTime(anchor.Year,1,1);
            if(mode==1){
                count=(Start.AddMonths(3)-Start).Days;
                Columns=(count+(Start-Monday(Start)).Days+6)/7;
            }
            if(mode==2)count=(Monday(new DateTime(anchor.Year+1,1,4))-Start).Days/7;
            Rows=mode==1?7:(count+Columns-1)/Columns;
            Cells=new Usage[count];Edges=new DateTime[count+1];
            for(int i=0;i<=count;i++)Edges[i]=Step(Start,mode,i);
            End=Edges[count];
            for(int i=0;i<count;i++)Cells[i]=Book.Sum(Edges[i],Edges[i+1],mode==0);
        }
        internal static string Label(DateTime a,DateTime b,int m){
            var ru=Dates.Ru;
            if(m==0 && a.Date==b.AddTicks(-1).Date)
                return a.ToString("d MMM",ru)+" · "+a.ToString("HH:mm")+"–"+(b.Hour==0?"24:00":b.ToString("HH:mm"));
            if(m==0)return a.ToString("dd.MM HH:mm")+" – "+b.ToString("dd.MM HH:mm");
            if(m==3 && b==a.AddMonths(1))return a.ToString("MMMM yyyy",ru);
            if(m==1 && b==a.AddDays(1))return a.ToString("ddd, d MMMM yyyy",ru);
            return a.ToString("d MMM"+(a.Year==b.AddDays(-1).Year?"":" yy"),ru)+" – "+b.AddDays(-1).ToString("d MMM yyyy",ru);
        }
        internal static string Csv(UsageBook book,DateTime from,DateTime to,int mode){
            var text=new StringBuilder("Начало;Конец (не включая);Токены;Токены профиля за дни;Токены локально;Вход;Из них из кеша;Выход;Из них рассуждения;События расхода;Активно (ч:мм:сс);Активно (мс);Лимит 5 ч (п.п., оценка);Лимит недели (п.п., оценка);Отметка сброса;Источник отметки\r\n");
            int detail=Step(from,mode,1)==to?new[]{0,0,1,1}[mode]:mode;
            for(var d=from;d<to;){
                var end=Step(d,detail,1);if(end>to)end=to;
                Row(text,d.ToString("yyyy-MM-dd HH:mm"),end.ToString("yyyy-MM-dd HH:mm"),book.Sum(d,end,detail==0));
                d=end;
            }
            Row(text,"Итого","",book.Sum(from,to,mode==0));
            return text.ToString();
        }
        static void Row(StringBuilder output,string from,string to,Usage s){
            var fields=new List<string>{from,to,s.Tokens.ToString(),s.Account.ToString()};
            foreach(long v in new[]{s.Local,s.Input,s.Cached,s.Output,s.Reasoning,s.Calls})
                fields.Add(s.Calls>0?v.ToString():"");
            fields.Add(s.Millis>0?s.Time:"");fields.Add(s.Millis>0?s.Millis.ToString():"");
            foreach(var value in new[]{s.Five,s.Week})fields.Add(value.HasValue?value.Value.ToString("0.##",Dates.Ru):"");
            fields.Add(s.Reset.HasValue?s.Reset.Value.ToString("yyyy-MM-dd HH:mm:ss"):"");
            fields.Add(s.Reset.HasValue?(s.Confirmed?"Codex Week":"По замерам"):"");
            output.Append(string.Join(";",fields)).Append("\r\n");
        }
    }

    internal sealed class ActivityView:Control {
        internal bool Saving;
        internal event Action Resized;
        float scale;
        Color ink,muted,accent,track,card,segment;
        Font normal,bold,digit;
        readonly Timer help=new Timer();
        bool showingHint;
        ActivityPage page;
        UsageBook book=new UsageBook();
        internal bool Empty{get{return book.Days.Count==0 && book.Hours.Count==0;}}
        int mode=1,hot=-1;
        DateTime anchor=DateTime.Today;
        DateTime? first,last;
        bool cumulative,selecting,menuOpen;
        string status="Загрузка…";
        static readonly string[] labels={"Часы","Дни","Недели","Месяцы"};
        readonly Rectangle[] tabs=new Rectangle[labels.Length];
        internal Rectangle Tab(int index){return tabs[index];}
        const TextFormatFlags TabFlags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter;
        void LayoutTabs(){
            int left=(int)Math.Round((Inset+4)*scale);
            int right=(int)Math.Round((CardWidth-Inset-4)*scale);
            int[] widths=Array.ConvertAll(labels,t=>TextRenderer.MeasureText(t,normal,Size.Empty,TabFlags).Width);
            int spare=right-left;
            foreach(int width in widths)spare-=width;
            double x=left;
            for(int i=0;i<tabs.Length;i++){
                int start=(int)Math.Round(x);
                x+=widths[i]+spare/(double)tabs.Length;
                tabs[i]=Rectangle.FromLTRB(start,(int)Math.Round(52*scale),(int)Math.Round(x),(int)Math.Round((52+Button)*scale));
            }
        }
        internal const int CardWidth=288;
        internal bool HasFiveHour;
        const int Inset=12,Inner=CardWidth-2*Inset,Button=WidgetStyle.Button,Nav=96,Gutter=4;
        const int Side=12,Pitch=Side+Gutter;
        int LeftEdge {get{return (CardWidth-Pitch*page.Columns+Gutter+(mode==3?0:mode==1?32:48))/2;}}
        int GridTop {get{return Nav+Button+(mode==1||mode==3?32:16);}}
        internal int Foot {get{return GridTop+page.Rows*Pitch-Gutter+36;}}
        internal int SummaryHeight {get{return 3*Button+16;}}
        int OptionHeight {get{return Button;}}
        internal int PanelHeight {get{return Foot+Button+8+SummaryHeight+12+8;}}
        internal bool ShowFive(Usage s){return HasFiveHour && s.Five.HasValue;}
        bool CanExport {get{return !Empty && (!selecting || last.HasValue);}}
        internal ActivityView(){
            help.Tick+=delegate{
                help.Stop();
                showingHint=!showingHint && Visible && hot>=0;
                if(showingHint){help.Interval=10000;help.Start();}
                Invalidate();
            };
            DoubleBuffered=true;TabStop=false;AccessibleName="Активность токенов";
            SetStyle(ControlStyles.ResizeRedraw,true);
            Rebuild();
        }
        internal void Theme(float size,Color back,Color fg,Color secondary){
            if(size==scale && BackColor==back)return;
            scale=size;BackColor=back;ink=fg;muted=secondary;
            bool light=back.GetBrightness()>.5f;
            card=light?Color.White:WidgetStyle.Card;
            track=light?Color.FromArgb(234,238,242):WidgetStyle.Control;
            segment=light?Color.White:WidgetStyle.Hover;
            if(!light){ink=Color.FromArgb(240,246,252);muted=Color.FromArgb(145,152,161);}
            accent=light?Color.FromArgb(0,93,176):Color.FromArgb(68,147,248);
            if(normal!=null){normal.Dispose();bold.Dispose();digit.Dispose();}
            normal=WidgetStyle.Body(size);
            LayoutTabs();
            bold=WidgetStyle.Heading(size);
            digit=WidgetStyle.Caption(size);
            Invalidate();
        }
        protected override void Dispose(bool disposing){
            if(disposing){help.Dispose();if(normal!=null){normal.Dispose();bold.Dispose();digit.Dispose();}}
            base.Dispose(disposing);
        }
        internal void Data(UsageBook value,string message){
            book=value??new UsageBook();status=message;
            if(value==null){first=last=null;anchor=DateTime.Today;selecting=cumulative=menuOpen=false;}
            Rebuild(false);
        }
        void Rebuild(bool changed=true){
            bool hadPage=page!=null;
            int previous=hadPage?PanelHeight:0;
            page=new ActivityPage(book,mode,anchor);
            ClearHover();Invalidate();
            if(hadPage && (changed || previous!=PanelHeight) && Resized!=null)Resized();
        }
        internal void SelectMode(int m){
            anchor=last??first??DateTime.Today;
            if(anchor>DateTime.Today)anchor=DateTime.Today;
            if(m==2)anchor=ActivityPage.Monday(anchor).AddDays(3);
            mode=m;first=last=null;selecting=cumulative=menuOpen=false;Rebuild();
        }
        internal void Choose(int n){
            if(n<0||n>=page.Cells.Length||page.Edges[n]>DateTime.Now)return;
            var t=page.Edges[n];
            menuOpen=false;
            if(selecting&&first.HasValue&&!last.HasValue)last=t;
            else {if(last.HasValue)selecting=false;first=t;last=null;}
            ClearHover();Invalidate();
        }
        void Navigate(int delta){
            menuOpen=false;
            if(delta==0){anchor=DateTime.Today;first=last=null;selecting=cumulative=false;}
            else {
                if(delta>0&&page.End>DateTime.Now||delta<0&&page.Start.Year<2001)return;
                anchor=mode==0?anchor.AddDays(delta):mode==1?anchor.AddMonths(3*delta):anchor.AddYears(delta);
                if(!selecting||last.HasValue){first=last=null;selecting=false;}
            }
            if(mode==2 && delta==0)anchor=ActivityPage.Monday(anchor).AddDays(3);
            Rebuild();
        }
        internal void Range(bool preview,out DateTime a,out DateTime b){
            bool hover=preview&&!last.HasValue&&hot>=0&&hot<page.Cells.Length;
            DateTime t=hover?page.Edges[hot]:(last??first??ActivityPage.Floor(DateTime.Now,mode));
            if(!first.HasValue&&!hover && (t>=page.End || t<page.Start))t=page.Edges[page.Cells.Length-1];
            a=t;b=ActivityPage.Step(t,mode,1);
            if(selecting && first.HasValue && (!last.HasValue||!hover)){
                if(first.Value<a)a=first.Value;
                if(first.Value>t)b=ActivityPage.Step(first.Value,mode,1);
            }else if(cumulative)a=page.Start;
        }
        internal RectangleF Box(int n){
            int offset=mode==1?((int)page.Start.DayOfWeek+6)%7:0;
            int col=mode==1?(n+offset)/7:n%page.Columns,row=mode==1?(n+offset)%7:n/page.Columns;
            float side=Pitch-Gutter;
            return new RectangleF(LeftEdge+col*Pitch,GridTop+row*Pitch,side,side);
        }
        internal int Hit(Point pt){
            if(scale<=0)return -1;
            float x=pt.X/scale-Inset,y=pt.Y/scale;
            if(x<0 || x>=Inner)return -1;
            if(y>=8 && y<8+Button && x>=Inner-Button)return CanExport?201:-1;
            if(y>=48 && y<88){
                for(int i=0;i<tabs.Length;i++)if(tabs[i].Contains(pt))return 210+i;
                return -1;
            }
            if(y>=Nav && y<Nav+Button){
                if(x<Button)return page.Start.Year>2000?203:-1;
                if(x>=Inner-Button)return page.End<=DateTime.Now?204:-1;
                return x>=40 && x<Inner-40?205:-1;
            }
            if(y>=Foot && y<Foot+Button)return 207;
            float optionY=y-Foot-Button-8;
            if(menuOpen && optionY>=0 && optionY<SummaryHeight){
                int row=(int)(optionY/(OptionHeight+8));
                if(optionY-row*(OptionHeight+8)<OptionHeight)return new[]{208,202,206}[row];
            }
            for(int i=0;i<page.Cells.Length;i++)if(Box(i).Contains(x+Inset,y)&&page.Edges[i]<=DateTime.Now)return i;
            return -1;
        }
        void ClearHover(){help.Stop();showingHint=false;hot=-1;}
        protected override void OnVisibleChanged(EventArgs e){
            if(!Visible)ClearHover();
            base.OnVisibleChanged(e);
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            int hit=Hit(e.Location);
            if(hot==hit)return;
            bool quick=showingHint;
            ClearHover();hot=hit;Cursor=hit>=0?Cursors.Hand:Cursors.Default;
            if(hit>=0 && hit<210){help.Interval=quick?100:380;help.Start();}
            Invalidate();
        }
        string[] Hint(int hit){
            if(hit>=0 && hit<page.Cells.Length){
                var u=page.Cells[hit];
                var lines=new List<string>{ActivityPage.Label(page.Edges[hit],page.Edges[hit+1],mode)};
                if(u.Reset.HasValue)lines.Add("Сброс "+(u.Confirmed?"":"≈ ")+u.Reset.Value.ToString("d MMM · HH:mm",Dates.Ru));
                if(u.Account.HasValue)lines.Add(u.LocalOnly>0?"Токены из профиля и с устройства":"Токены из профиля Codex");
                if(u.Calls>0)lines.Add("Локально: "+u.Local.ToString("N0",Dates.Ru)+" токенов");
                if(u.Millis>0||u.Limits!="")lines.Add("Время и лимиты по локальным замерам");
                lines.Add(selecting&&!last.HasValue?(first.HasValue?"Выберите конец периода":"Выберите начало периода"):"Нажмите, чтобы закрепить выбор");
                return lines.ToArray();
            }
            switch(hit){
                case 201:return new[]{"Скачать CSV за выбранный период"};
                case 202:return new[]{"Сумма с начала календаря","До выбранной ячейки включительно"};
                case 203:return new[]{"Раньше"};
                case 204:return new[]{"Позже"};
                case 205:return new[]{"Вернуться к текущей дате"};
                case 206:return new[]{"Выберите начало и конец периода"};
                case 207:return new[]{"Выбрать период для сводки и CSV"};
                default:return null;
            }
        }
        void DrawHint(Graphics g){
            if(!showingHint)return;
            var lines=Hint(hot);
            if(lines==null)return;
            bool cell=hot<page.Cells.Length;
            int h=20+lines.Length*16;
            int y=cell?Nav+Button-h:hot==201?48:hot>=206||hot==202?Foot-h-8:Nav+Button+8;
            int w=0;
            for(int i=0;i<lines.Length;i++){
                var font=lines.Length==1?normal:i==0?bold:normal;
                int width=TextRenderer.MeasureText(lines[i],font,Size.Empty,TabFlags).Width;
                w=Math.Max(w,(int)Math.Ceiling(width/(4*scale))*4+24);
            }
            w=Math.Min(w,Inner);
            int x=hot==203?Inset:hot==201||hot==204?CardWidth-Inset-w:(CardWidth-w)/2;
            bool light=card.GetBrightness()>.5f;
            int panelTop=cell?(h<=80?48:8):y;
            if(cell){
                x=Inset;w=Inner;
                y=panelTop+(Nav+Button-panelTop-h)/2;
                Block(g,new RectangleF(4,panelTop-4,CardWidth-8,Nav+Button-panelTop+8),card,4);
            }else Block(g,new RectangleF(x,y+3,w,h),Color.FromArgb(65,0,0,0),8);
            Block(g,new RectangleF(x,panelTop,w,cell?Nav+Button-panelTop:h),light?WidgetStyle.Card:WidgetStyle.Hover,8);
            for(int i=0;i<lines.Length;i++){
                var color=i==0?Color.FromArgb(240,246,252):cell&&i==lines.Length-1?Color.FromArgb(121,192,255):Color.FromArgb(201,209,217);
                TextAt(g,lines[i],x+12,y+8+i*16+(i==0?0:4),w-24,lines.Length==1?20:16,color,i==0&&lines.Length>1);
            }
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);ClearHover();Invalidate();}
        protected override void OnMouseClick(MouseEventArgs e){
            base.OnMouseClick(e);
            if(e.Button==MouseButtons.Left)ActivateItem(Hit(e.Location));
        }
        internal void ActivateItem(int hit){
            ClearHover();Invalidate();
            if(hit<0)return;
            if(hit==201){Export();return;}
            if(hit==207){menuOpen=!menuOpen;return;}
            if(hit==202 || hit==206 || hit==208){
                menuOpen=false;
                if(hit==206)first=null;else first=last??first;
                last=null;selecting=hit==206;cumulative=hit==202;
                Invalidate();return;
            }
            if(hit>=210 && hit<=213){SelectMode(hit-210);return;}
            if(hit==205||hit==203||hit==204){Navigate(hit==205?0:hit==203?-1:1);return;}
            Choose(hit);
        }
        void Export(){
            if(Saving || (selecting && !last.HasValue))return;
            DateTime a,b;Range(false,out a,out b);
            if(a>=b || book.Days.Count+book.Hours.Count==0)return;
            Saving=true;
            try{
                using(var dialog=new SaveFileDialog {Filter="CSV (*.csv)|*.csv",FileName="CodexWeek-"+a.ToString("yyyy-MM-dd")+"-"+labels[mode]+".csv"}){
                    if(dialog.ShowDialog(FindForm())==DialogResult.OK)
                        File.WriteAllText(dialog.FileName,ActivityPage.Csv(book,a,b,mode),new UTF8Encoding(true));
                }
            }catch(Exception){MessageBox.Show(FindForm(),"Не удалось сохранить CSV. Проверьте папку и повторите попытку.","Codex Week");}
            finally{Saving=false;ClearHover();Invalidate();}
        }
        void TextAt(Graphics g,string value,int x,int y,int width,int h,Color color,bool strong=false,bool center=false,bool small=false,bool right=false){
            var r=Rectangle.Round(new RectangleF(x*scale,y*scale,width*scale,h*scale));
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g,value,small?digit:strong?bold:normal,r,color,center?flags|TextFormatFlags.HorizontalCenter:right?flags|TextFormatFlags.Right:flags);
        }
        void Block(Graphics g,RectangleF r,Color color,float radius){
            using(var path=CodexWeek.Paint.Round(r.X*scale,r.Y*scale,r.Width*scale,r.Height*scale,radius*scale))
            using(var brush=new SolidBrush(color))g.FillPath(brush,path);
        }
        void Star(Graphics g,float x,float y,float r){
            var state=g.Save();
            g.TranslateTransform(x*scale,y*scale);g.ScaleTransform(r*scale,r*scale);
            using(var p=new GraphicsPath()){
                p.AddBezier(0,-1,.16f,-.27f,.27f,-.16f,1,0);
                p.AddBezier(1,0,.27f,.16f,.16f,.27f,0,1);
                p.AddBezier(0,1,-.16f,.27f,-.27f,.16f,-1,0);
                p.AddBezier(-1,0,-.27f,-.16f,-.16f,-.27f,0,-1);
                p.CloseFigure();g.FillPath(Brushes.White,p);
            }
            g.Restore(state);
        }
        void Stroke(Graphics g,Color color,params PointF[] points){
            using(var p=new Pen(color,1.6f*scale)){
                p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                for(int i=0;i<points.Length;i++)points[i]=new PointF(points[i].X*scale,points[i].Y*scale);
                g.DrawLines(p,points);
            }
        }
        void Arrow(Graphics g,int x,int dir,bool enabled){
            Block(g,new RectangleF(x,Nav,Button,Button),enabled&&hot==(dir<0?203:204)?segment:track,7);
            float cx=x+16,cy=Nav+16;
            Stroke(g,enabled?ink:Color.FromArgb(110,muted),new PointF(cx-2*dir,cy-4),new PointF(cx+2*dir,cy),new PointF(cx-2*dir,cy+4));
        }
        void Download(Graphics g){
            const int cx=CardWidth-Inset-Button/2;
            Block(g,new RectangleF(cx-Button/2,8,Button,Button),hot==201?segment:track,8);
            Color fg=CanExport?ink:Color.FromArgb(105,muted);
            Stroke(g,fg,new PointF(cx,18),new PointF(cx,26));
            Stroke(g,fg,new PointF(cx-4,22),new PointF(cx,26),new PointF(cx+4,22));
            Stroke(g,fg,new PointF(cx-6,30),new PointF(cx+6,30));
        }
        protected override void OnPaint(PaintEventArgs e){
            if(normal==null)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Block(g,new RectangleF(0,0,CardWidth,PanelHeight-8),card,8);
            TextAt(g,"Активность токенов",12,8,Inner-40,Button,ink,true);
            Download(g);
            Block(g,new RectangleF(Inset,48,Inner,Button+8),track,8);
            for(int i=0;i<labels.Length;i++){
                var tab=tabs[i];
                if(i==mode || hot==210+i)Block(g,new RectangleF(tab.X/scale,tab.Y/scale,tab.Width/scale,tab.Height/scale),i==mode?Color.FromArgb(31,111,235):segment,6);
                TextRenderer.DrawText(g,labels[i],normal,tab,i==mode?Color.White:ink,TabFlags);
            }
            string title=mode==0?anchor.ToString("d MMMM yyyy",Dates.Ru):
                mode==1?Dates.Ru.TextInfo.ToTitleCase(page.Start.ToString(page.Start.Year==anchor.Year?"MMM":"MMM yy",Dates.Ru)+" – "+anchor.ToString("MMM yyyy",Dates.Ru)):anchor.Year.ToString();
            Arrow(g,Inset,-1,page.Start.Year>2000);Arrow(g,CardWidth-Inset-Button,1,page.End<=DateTime.Now);
            Block(g,new RectangleF(52,Nav,Inner-80,Button),hot==205?segment:track,7);
            TextAt(g,title,52,Nav,Inner-80,Button,ink,true,true);
            DrawAxes(g);
            DrawGrid(g);
            DrawStats(g);
            DrawHint(g);
        }
        void DrawAxes(Graphics g){
            if(mode==1){
                string[] days={"Пн","Ср","Пт","Вс"};
                for(int i=0;i<4;i++)TextAt(g,days[i],LeftEdge-32,GridTop-4+i*32,24,20,muted,false,true);
                for(int i=0;i<page.Cells.Length;i++){
                    if(page.Edges[i].Day!=1)continue;
                    TextAt(g,page.Edges[i].ToString("MMM",Dates.Ru).TrimEnd('.'),(int)Box(i).Left,GridTop-24,48,20,muted);
                }
            }else if(mode==3){
                for(int i=0;i<12;i+=3)TextAt(g,page.Edges[i].ToString("MMM",Dates.Ru).TrimEnd('.'),(int)Box(i).Left,GridTop-24,44,20,muted);
            }else{
                for(int i=0;i<page.Rows;i++){
                    int start=i*page.Columns+(mode==2?1:0);
                    int end=Math.Min(start+page.Columns-1,page.Cells.Length+(mode==2?0:-1));
                    string label=start.ToString("00")+(start==end?"":"–"+end.ToString("00"));
                    TextAt(g,label,LeftEdge-48,GridTop-4+i*Pitch,40,20,muted,false,false,true,true);
                }
            }
        }
        void DrawGrid(Graphics g){
            DateTime a,b;Range(false,out a,out b);
            double peak=1;
            foreach(var c in page.Cells)peak=Math.Max(peak,c.Tokens??0);
            var colors=card.GetBrightness()>.5f?WidgetStyle.LightActivity:WidgetStyle.DarkActivity;
            int legend=Foot-24;
            TextAt(g,"Меньше",32,legend-4,64,20,muted,false,false,false,true);
            for(int i=0;i<colors.Length;i++)Block(g,new RectangleF(106+i*16,legend,12,12),colors[i],3);
            TextAt(g,"Больше",192,legend-4,64,20,muted);
            for(int i=0;i<page.Cells.Length;i++){
                var cell=page.Cells[i];var r=Box(i);
                bool future=page.Edges[i]>DateTime.Now;
                double n=cell.Tokens??0;
                int index=future||n<=0?0:Math.Min(4,1+(int)(4*n/peak));
                var fill=colors[index];
                if(hot==i)fill=Color.FromArgb(68,147,248);
                else if(page.Edges[i]==a || page.Edges[i+1]==b)fill=Color.FromArgb(31,111,235);
                else if((cumulative || last.HasValue) && (page.Edges[i]<a || page.Edges[i]>=b))fill=Color.FromArgb(100,fill);
                Block(g,r,fill,2);
                if(cell.Reset.HasValue && !future)Star(g,r.Left+Side/2,r.Top+Side/2,4);
            }
        }
        void DrawStats(Graphics g){
            DateTime a,b;Range(!menuOpen,out a,out b);
            var s=book.Sum(a,b,mode==0);
            int y=Foot;
            bool pending=selecting&&!last.HasValue;
            string title=ActivityPage.Label(a,b,mode);
            if(pending)title=first.HasValue?"Выберите конец периода":"Выберите начало периода";
            Block(g,new RectangleF(Inset,y,Inner,Button),hot==207||menuOpen?segment:track,7);
            if(!pending && s.Reset.HasValue)Star(g,24,y+16,4);
            TextAt(g,title,32,y,CardWidth-64,Button,ink,true,true);
            int dy=menuOpen?-2:2;
            Stroke(g,muted,new PointF(256,y+16-dy),new PointF(260,y+16+dy),new PointF(264,y+16-dy));
            y+=Button+8;
            if(menuOpen){
                DateTime end=last??first??ActivityPage.Step(b,mode,-1);
                string span=ActivityPage.Label(page.Start,ActivityPage.Step(end,mode,1),mode);
                string[] items={new[]{"Один час","Один день","Одна неделя","Один месяц"}[mode],"Итого за "+span,"Указать свой период"};
                int[] keys={208,202,206};
                for(int i=0;i<items.Length;i++){
                    int top=y+i*(OptionHeight+8);
                    Block(g,new RectangleF(Inset,top,Inner,OptionHeight),hot==keys[i]?segment:track,6);
                    TextAt(g,items[i],Inset,top,Inner,OptionHeight,i==(selecting?2:cumulative?1:0)?accent:ink,false,true);
                }
                return;
            }
            Block(g,new RectangleF(Inset,y,Inner,SummaryHeight),card.GetBrightness()>.5f?track:Color.FromArgb(33,38,45),7);
            if(pending && !first.HasValue){
                y+=(SummaryHeight-72)/2;
                TextAt(g,"Нажмите две ячейки",Inset,y,Inner,24,ink,true,true);
                TextAt(g,"От первой даты до последней.",Inset,y+24,Inner,24,muted,false,true);
                TextAt(g,"Страницы можно листать.",Inset,y+48,Inner,24,muted,false,true);
                return;
            }
            bool loading=status.EndsWith("…");
            string missing=loading?"Загрузка…":"Нет данных";
            bool five=ShowFive(s);
            int step=five?24:(SummaryHeight-40)/2;
            Stat(g,y+8,"Токены",s.Tokens.HasValue?s.Tokens.Value.ToString("N0",Dates.Ru):missing);
            Stat(g,y+8+step,"В работе",s.Millis>0?s.Time:missing);
            if(five)Stat(g,y+56,"Из лимита на 5 ч",Percent(s.Five));
            if(status!="" && !five && !s.Week.HasValue)
                TextAt(g,status,Inset,y+SummaryHeight-32,Inner,24,muted,false,true);
            else Stat(g,y+SummaryHeight-32,"Из лимита недели",Percent(s.Week));
        }
        static string Percent(double? v){return v.HasValue?"≈ "+v.Value.ToString("0.#",Dates.Ru)+" %":"Нет замеров";}
        void Stat(Graphics g,int y,string caption,string value){
            int split=caption.StartsWith("Из ")?148:104;
            TextAt(g,caption,24,y,split-24,24,muted);
            TextAt(g,value,split,y,CardWidth-24-split,24,ink,true,false,false,true);
        }
    }
}
