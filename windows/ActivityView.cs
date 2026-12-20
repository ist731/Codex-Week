using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using System.Collections.Generic;

namespace CodexWeek {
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
            Columns=new[]{8,7,9,6}[mode];
            int count=new[]{24,DateTime.DaysInMonth(anchor.Year,anchor.Month),52,12}[mode];
            Start=mode==0?anchor.Date:mode==1?new DateTime(anchor.Year,anchor.Month,1):
                mode==2?Monday(new DateTime(anchor.Year,1,4)):new DateTime(anchor.Year,1,1);
            if(mode==2)count=(Monday(new DateTime(anchor.Year+1,1,4))-Start).Days/7;
            Rows=(count+(mode==1?((int)Start.DayOfWeek+6)%7:0)+Columns-1)/Columns;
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
        readonly ToolTip help=new ToolTip{InitialDelay=380,ReshowDelay=100,AutoPopDelay=10000,ShowAlways=true};
        ActivityPage page;
        UsageBook book=new UsageBook();
        internal bool Empty{get{return book.Days.Count==0 && book.Hours.Count==0;}}
        int mode=1,hot=-1;
        DateTime anchor=DateTime.Today;
        DateTime? first,last;
        bool cumulative,selecting,menuOpen;
        string status="Загрузка…";
        static readonly string[] labels={"Часы","Дни","Недели","Месяцы"};
        internal int Reduce;
        const int Inset=10,Inner=230,Button=34,Nav=96,Gutter=6;
        float Pitch {get{return (Inner+Gutter)/(float)page.Columns-Math.Min(Reduce,mode==1?7:mode==3?6:1);}}
        float LeftEdge {get{return (250-Pitch*page.Columns+Gutter)/2;}}
        int GridTop {get{return Nav+Button+(mode==1?34:12);}}
        internal int Foot {get{return GridTop+(int)Math.Ceiling(page.Rows*Pitch)-Gutter+12;}}
        internal int PanelHeight {get{return Foot+Button+8+114+10+7;}}
        bool CanExport {get{return !Empty && (!selecting || last.HasValue);}}
        internal ActivityView(){
            DoubleBuffered=true;TabStop=false;AccessibleName="Активность токенов";
            SetStyle(ControlStyles.ResizeRedraw,true);
            Rebuild();
        }
        internal void Theme(float size,Color back,Color fg,Color secondary){
            if(size==scale && BackColor==back)return;
            scale=size;BackColor=back;ink=fg;muted=secondary;
            bool light=back.GetBrightness()>.5f;
            card=light?Color.FromArgb(235,236,238):Color.FromArgb(57,57,59);
            track=light?Color.FromArgb(216,218,222):Color.FromArgb(44,44,46);
            segment=light?Color.White:Color.FromArgb(84,84,87);
            accent=light?Color.FromArgb(0,93,176):Color.FromArgb(125,201,255);
            if(normal!=null){normal.Dispose();bold.Dispose();digit.Dispose();}
            normal=new Font("Segoe UI",12f*size,GraphicsUnit.Pixel);
            bold=new Font("Segoe UI Semibold",12.6f*size,GraphicsUnit.Pixel);
            digit=new Font("Segoe UI Semibold",10.5f*size,GraphicsUnit.Pixel);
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
            hot=-1;Invalidate();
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
            hot=-1;Invalidate();
        }
        void Navigate(int delta){
            menuOpen=false;
            if(delta==0){anchor=DateTime.Today;first=last=null;selecting=cumulative=false;}
            else {
                if(delta>0&&page.End>DateTime.Now||delta<0&&page.Start.Year<2001)return;
                anchor=mode==0?anchor.AddDays(delta):mode==1?anchor.AddMonths(delta):anchor.AddYears(delta);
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
            int col=(n+offset)%page.Columns,row=(n+offset)/page.Columns;
            float side=Pitch-Gutter;
            return new RectangleF(LeftEdge+col*Pitch,GridTop+row*Pitch,side,side);
        }
        internal int Hit(Point pt){
            if(scale<=0)return -1;
            float x=pt.X/scale-Inset,y=pt.Y/scale;
            if(x<0 || x>=Inner)return -1;
            if(y>=10 && y<44 && x>=Inner-Button)return CanExport?201:-1;
            if(y>=54 && y<88)return 210+(int)(x*4/Inner);
            if(y>=Nav && y<Nav+Button){
                if(x<Button)return page.Start.Year>2000?203:-1;
                if(x>=Inner-Button)return page.End<=DateTime.Now?204:-1;
                return x>=42 && x<Inner-42?205:-1;
            }
            if(y>=Foot && y<Foot+Button)return 207;
            if(menuOpen && y>=Foot+42 && y<Foot+156){
                int row=(int)(y-Foot-42)/40;
                if(y-Foot-42-row*40<34)return new[]{208,202,206}[row];
            }
            for(int i=0;i<page.Cells.Length;i++)if(Box(i).Contains(x+Inset,y)&&page.Edges[i]<=DateTime.Now)return i;
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);int hit=Hit(e.Location);
            if(hot==hit)return;hot=hit;Cursor=hit>=0?Cursors.Hand:Cursors.Default;
            string info=hit==201?"Скачать CSV за выбранный период":hit==202?"Сумма от начала календаря до выбранной ячейки включительно":
                hit==205?"Вернуться к текущей дате":hit==203?"Раньше":hit==204?"Позже":hit==206?"Выберите первую и последнюю ячейку":
                hit==207?"Выбрать период для сводки и CSV":"";
            if(hit>=0 && hit<page.Cells.Length){
                var u=page.Cells[hit];
                info=selecting&&!last.HasValue?(first.HasValue&&!last.HasValue?"Выберите конец периода":"Выберите начало периода"):"Нажмите, чтобы закрепить значение";
                if(u.Reset.HasValue)info+="\nСброс "+(u.Confirmed?"":"≈ ")+u.Reset.Value.ToString("d MMM HH:mm",Dates.Ru);
                if(u.Account.HasValue)info+=u.LocalOnly>0?"\nДни без данных профиля дополнены локально":"\nТокены по данным профиля Codex";
                if(u.Calls>0)info+="\nНа этом устройстве: "+u.Local.ToString("N0",Dates.Ru)+" токенов";
                if(u.Millis>0||u.Limits!="")info+="\nВремя и расход лимитов — по локальным замерам";
            }
            help.SetToolTip(this,info);Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hot=-1;Invalidate();}
        protected override void OnMouseClick(MouseEventArgs e){
            base.OnMouseClick(e);
            if(e.Button==MouseButtons.Left)ActivateItem(Hit(e.Location));
        }
        internal void ActivateItem(int hit){
            if(hit<0)return;
            if(hit==201){Export();return;}
            if(hit==207){menuOpen=!menuOpen;hot=-1;Invalidate();return;}
            if(hit==202 || hit==206 || hit==208){
                menuOpen=false;hot=-1;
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
            finally{Saving=false;hot=-1;Invalidate();}
        }
        void TextAt(Graphics g,string value,int x,int y,int width,int h,Color color,bool strong=false,bool center=false,bool small=false,bool right=false){
            var r=Rectangle.Round(new RectangleF(x*scale,y*scale,width*scale,h*scale));
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g,value,small?digit:strong?bold:normal,r,color,center?flags|TextFormatFlags.HorizontalCenter:right?flags|TextFormatFlags.Right:flags);
        }
        void Block(Graphics g,RectangleF r,Color color,float radius,bool outline=false){
            using(var path=CodexWeek.Paint.Round(r.X*scale,r.Y*scale,r.Width*scale,r.Height*scale,radius*scale)){
                if(outline){using(var pen=new Pen(color,Math.Max(1f,scale)))g.DrawPath(pen,path);}
                else using(var brush=new SolidBrush(color))g.FillPath(brush,path);
            }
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
            float cx=x+17,cy=Nav+17;
            Stroke(g,enabled?ink:Color.FromArgb(110,muted),new PointF(cx-2*dir,cy-4),new PointF(cx+2*dir,cy),new PointF(cx-2*dir,cy+4));
        }
        void Download(Graphics g){
            Block(g,new RectangleF(206,10,Button,Button),hot==201?segment:track,7);
            Color fg=CanExport?ink:Color.FromArgb(105,muted);
            Stroke(g,fg,new PointF(223,19),new PointF(223,29));
            Stroke(g,fg,new PointF(218.5f,25),new PointF(223,29.5f),new PointF(227.5f,25));
            Stroke(g,fg,new PointF(216,34),new PointF(230,34));
        }
        protected override void OnPaint(PaintEventArgs e){
            if(normal==null)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Block(g,new RectangleF(0,0,250,PanelHeight-7),card,10);
            TextAt(g,"Активность токенов",12,10,187,Button,ink,true);
            Download(g);
            Block(g,new RectangleF(Inset,54,Inner,Button),track,8);
            for(int i=0;i<labels.Length;i++){
                int x=13+56*i;
                if(i==mode || hot==210+i)Block(g,new RectangleF(x,57,56,28),i==mode?segment:card,6);
                TextAt(g,labels[i],x,57,56,28,i==mode?ink:muted,false,true);
            }
            string title=mode==0?anchor.ToString("d MMMM yyyy",Dates.Ru):
                mode==1?Dates.Ru.TextInfo.ToTitleCase(anchor.ToString("MMMM yyyy",Dates.Ru)):anchor.Year.ToString();
            Arrow(g,10,-1,page.Start.Year>2000);Arrow(g,206,1,page.End<=DateTime.Now);
            Block(g,new RectangleF(52,Nav,146,Button),hot==205?segment:track,7);
            TextAt(g,title,52,Nav,146,Button,ink,true,true);
            if(mode==1){
                string[] days={"Пн","Вт","Ср","Чт","Пт","Сб","Вс"};
                for(int i=0;i<7;i++)TextAt(g,days[i],(int)Math.Round(LeftEdge+i*Pitch),137,(int)Math.Round(Pitch-Gutter),21,muted,false,true);
            }
            DrawGrid(g);
            DrawStats(g);
        }
        void DrawGrid(Graphics g){
            DateTime a,b;Range(false,out a,out b);
            double peak=1;
            foreach(var c in page.Cells)peak=Math.Max(peak,c.Tokens??0);
            var blues=new[]{Color.FromArgb(26,73,111),Color.FromArgb(15,92,155),Color.FromArgb(12,111,189),Color.FromArgb(20,126,207)};
            var gray=new[]{67,82,99,117};
            for(int i=0;i<page.Cells.Length;i++){
                var cell=page.Cells[i];var r=Box(i);
                bool future=page.Edges[i]>DateTime.Now;
                double n=cell.Tokens??0;
                bool selected=page.Edges[i]>=a && page.Edges[i]<b;
                int index=Math.Min(3,(int)(4*Math.Sqrt(n/peak)));
                int v=gray[index];
                var fill=n<=0?track:mode==2?Color.FromArgb(v,v,v+2):blues[index];
                if(!future)Block(g,r,fill,5);
                if(hot==i||selected)Block(g,r,mode==2||hot==i?ink:accent,5,true);
                string label=mode==0?i.ToString("00"):mode==3?page.Edges[i].ToString("MMM",Dates.Ru).TrimEnd('.'):(i+1).ToString();
                var faint=Color.FromArgb((muted.R+card.R)/2,(muted.G+card.G)/2,(muted.B+card.B)/2);
                TextAt(g,label,(int)Math.Round(r.Left),(int)Math.Round(r.Top),(int)Math.Round(r.Width),(int)Math.Round(r.Height),
                    future?faint:n>0?Color.White:muted,false,true,r.Width<23);
                if(cell.Reset.HasValue && !future)Star(g,r.Right-1,r.Top+1,5);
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
            if(!pending && s.Reset.HasValue)Star(g,24,y+17,5.6f);
            TextAt(g,title,34,y,182,Button,ink,true,true);
            int dy=menuOpen?-2:2;
            Stroke(g,muted,new PointF(219,y+17-dy),new PointF(223,y+17+dy),new PointF(227,y+17-dy));
            y+=42;
            if(menuOpen){
                DateTime end=last??first??ActivityPage.Step(b,mode,-1);
                string span=ActivityPage.Label(page.Start,ActivityPage.Step(end,mode,1),mode);
                string[] items={new[]{"Один час","Один день","Одна неделя","Один месяц"}[mode],"Итого за "+span,"Указать свой период"};
                int[] keys={208,202,206};
                for(int i=0;i<items.Length;i++){
                    Block(g,new RectangleF(Inset,y+i*40,Inner,Button),hot==keys[i]?segment:track,7);
                    TextAt(g,items[i],12,y+i*40,226,Button,i==(selecting?2:cumulative?1:0)?accent:ink,false,true);
                }
                return;
            }
            Block(g,new RectangleF(Inset,y,Inner,114),track,7);
            if(pending && !first.HasValue){
                TextAt(g,"Нажмите две ячейки",15,y+25,220,24,ink,true,true);
                TextAt(g,"От первой даты до последней.",15,y+53,220,22,muted,false,true);
                TextAt(g,"Страницы можно листать.",15,y+75,220,20,muted,false,true);
                return;
            }
            bool loading=status.EndsWith("…");
            string missing=loading?"Загрузка…":"Нет данных";
            Stat(g,y+6,"Токены",s.Tokens.HasValue?s.Tokens.Value.ToString("N0",Dates.Ru):missing);
            Stat(g,y+32,"В работе",s.Millis>0?s.Time:missing);
            if(status!="" && s.Limits==""){
                TextAt(g,status,14,y+64,222,38,muted,false,true);
            }else{
                Stat(g,y+58,"Из лимита на 5 ч",Percent(s.Five));
                Stat(g,y+84,"Из лимита недели",Percent(s.Week));
            }
        }
        static string Percent(double? v){return v.HasValue?"≈ "+v.Value.ToString("0.#",Dates.Ru)+" %":"Нет замеров";}
        void Stat(Graphics g,int y,string caption,string value){
            int split=caption.StartsWith("Из ")?138:104;
            TextAt(g,caption,20,y,split-20,24,muted);
            TextAt(g,value,split,y,230-split,24,ink,true,false,false,true);
        }
    }
}
