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
            Columns=new[]{12,7,13,6,5}[mode];
            int count=new[]{24,DateTime.DaysInMonth(anchor.Year,anchor.Month),52,12,5}[mode];
            Start=mode==0?anchor.Date:mode==1?new DateTime(anchor.Year,anchor.Month,1):
                mode==2?Monday(new DateTime(anchor.Year,1,4)):new DateTime(anchor.Year-(mode==4?4:0),1,1);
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
            if(m==4)return a.Year==b.Year-1?a.Year.ToString():a.Year+" – "+(b.Year-1);
            if(m==3 && b==a.AddMonths(1))return a.ToString("MMMM yyyy",ru);
            if(m==1 && b==a.AddDays(1))return a.ToString("ddd, d MMMM yyyy",ru);
            return a.ToString("d MMM"+(a.Year==b.AddDays(-1).Year?"":" yy"),ru)+" – "+b.AddDays(-1).ToString("d MMM yyyy",ru);
        }
        internal static string Csv(UsageBook book,DateTime from,DateTime to,int mode){
            var text=new StringBuilder("Начало;Конец (не включая);Токены;Токены профиля за дни;Токены локально;Вход;Из них из кеша;Выход;Из них рассуждения;События расхода;Активно (ч:мм:сс);Активно (мс);Лимит 5 ч (п.п., оценка);Лимит недели (п.п., оценка);Отметка сброса;Источник отметки\r\n");
            int detail=Step(from,mode,1)==to?new[]{0,0,1,1,3}[mode]:mode;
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
        bool cumulative,selecting;
        string status="Загрузка…";
        static readonly string[] labels={"Часы","Дни","Недели","Месяцы","Годы"};
        internal int Reduce;
        int StepY {get{return new[]{20,27-Reduce,18,35,43}[mode];}}
        int GridTop {get{return mode==1?105:92;}}
        int Foot {get{return GridTop+page.Rows*StepY+4;}}
        internal int PanelHeight {get{return Foot+119;}}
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
            normal=new Font("Segoe UI",10.9f*size,GraphicsUnit.Pixel);
            bold=new Font("Segoe UI Semibold",12.1f*size,GraphicsUnit.Pixel);
            digit=new Font("Segoe UI Semibold",10*size,GraphicsUnit.Pixel);
            Invalidate();
        }
        protected override void Dispose(bool disposing){
            if(disposing){help.Dispose();if(normal!=null){normal.Dispose();bold.Dispose();digit.Dispose();}}
            base.Dispose(disposing);
        }
        internal void Data(UsageBook value,string message){
            book=value??new UsageBook();status=message;
            if(value==null){first=last=null;anchor=DateTime.Today;selecting=false;}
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
            mode=m;first=last=null;selecting=false;cumulative=false;Rebuild();
        }
        internal void Choose(int n){
            if(n<0||n>=page.Cells.Length||page.Edges[n]>DateTime.Now)return;
            var t=page.Edges[n];
            if(selecting&&first.HasValue&&!last.HasValue)last=t;
            else {first=t;last=null;}
            hot=-1;Invalidate();
        }
        void Navigate(int delta){
            if(delta==0){anchor=DateTime.Today;first=last=null;selecting=false;}
            else {
                if(delta>0&&page.End>DateTime.Now||delta<0&&page.Start.Year<2001)return;
                anchor=mode==0?anchor.AddDays(delta):mode==1?anchor.AddMonths(delta):anchor.AddYears(delta*(mode==4?5:1));
                if(!selecting||last.HasValue)first=last=null;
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
            float w=234f/page.Columns,side=Math.Min(w-2.6f,StepY-3);
            return new RectangleF(8+col*w+(w-side)/2,GridTop+row*StepY+(StepY-side)/2,side,side);
        }
        int Hit(Point pt){
            if(scale<=0)return -1;
            float x=pt.X/scale,y=pt.Y/scale;
            if(y<31)return x>=160?201:-1;
            if(y<60)return 210+Math.Max(0,Math.Min(4,(int)((x-10)/46)));
            if(y<90)return x<40?203:x>210?204:205;
            if(y>=Foot+81)return x<151?202:206;
            for(int i=0;i<page.Cells.Length;i++)if(Box(i).Contains(x,y)&&page.Edges[i]<=DateTime.Now)return i;
            return -1;
        }
        string CumulativeLabel(){
            return "Итог "+(mode==0?"с 00:00":mode==1?"с "+page.Start.ToString("d MMMM",Dates.Ru):
                mode==2?"с 1-й недели":mode==3?"с января":"с "+page.Start.Year+" г.");
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);int hit=Hit(e.Location);
            if(hot==hit)return;hot=hit;Cursor=hit>=0?Cursors.Hand:Cursors.Default;
            string info=hit==201?"Сохранить таблицу за выбранный период":hit==202?CumulativeLabel()+" по выбранную ячейку включительно":
                hit==205?"Вернуться к текущей дате":hit==203?"Раньше":hit==204?"Позже":hit==206?"Выберите первую и последнюю ячейку интервала":"";
            if(hit>=0 && hit<page.Cells.Length){
                var u=page.Cells[hit];
                info=selecting?(first.HasValue&&!last.HasValue?"Выберите конец периода":"Выберите начало периода"):"Нажмите, чтобы закрепить значение";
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
            if(hit==202){cumulative=!cumulative;selecting=false;first=last??first;last=null;Invalidate();return;}
            if(hit==206){selecting=!selecting;first=last=null;cumulative=false;Invalidate();return;}
            if(hit>=210){SelectMode(hit-210);return;}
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
        void TextAt(Graphics g,string value,int x,int y,int width,int h,Color color,bool strong=false,bool center=false,bool small=false){
            var r=Rectangle.Round(new RectangleF(x*scale,y*scale,width*scale,h*scale));
            var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g,value,small?digit:strong?bold:normal,r,color,center?flags|TextFormatFlags.HorizontalCenter:flags);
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
        void Arrow(Graphics g,int x,int dir,bool enabled){
            Block(g,new RectangleF(x,63,26,23),enabled&&hot==(dir<0?203:204)?segment:track,6);
            using(var p=new Pen(enabled?ink:Color.FromArgb(110,muted),1.5f*scale)){
                p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                g.DrawLines(p,new[]{new PointF((x+13-1.6f*dir)*scale,71*scale),new PointF((x+13+1.6f*dir)*scale,74.5f*scale),new PointF((x+13-1.6f*dir)*scale,78*scale)});
            }
        }
        void Toggle(Graphics g,int x,int y,bool on){
            Block(g,new RectangleF(x,y,21,12),on?accent:segment,5.9f);
            g.FillEllipse(on?Brushes.Black:Brushes.White,(x+(on?11:2))*scale,(y+2)*scale,8*scale,8*scale);
        }
        protected override void OnPaint(PaintEventArgs e){
            if(normal==null)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Block(g,new RectangleF(0,0,250,PanelHeight-7),card,8);
            TextAt(g,"Активность токенов",10,3,150,26,ink,true);
            TextAt(g,"Скачать CSV",162,3,82,26,book.Days.Count+book.Hours.Count>0 && (!selecting||last.HasValue)?accent:muted,false,true);
            Block(g,new RectangleF(8,31,234,27),track,6);
            for(int i=0;i<5;i++){
                if(i==mode || hot==210+i)Block(g,new RectangleF(10+i*46,33,46,23),i==mode?segment:card,5);
                TextAt(g,labels[i],10+i*46,33,46,22,i==mode?ink:muted,false,true);
            }
            string title=mode==0?anchor.ToString("d MMMM yyyy",Dates.Ru):
                mode==1?Dates.Ru.TextInfo.ToTitleCase(anchor.ToString("MMMM yyyy",Dates.Ru)):
                mode==4?page.Start.Year+" – "+(page.End.Year-1):anchor.Year.ToString();
            Arrow(g,8,-1,page.Start.Year>2000);Arrow(g,216,1,page.End<=DateTime.Now);
            TextAt(g,title,35,62,180,24,ink,true,true);
            if(mode==1){
                string[] days={"Пн","Вт","Ср","Чт","Пт","Сб","Вс"};
                for(int i=0;i<7;i++)TextAt(g,days[i],8+(int)(i*234f/7),88,33,16,muted,false,true,true);
            }
            DateTime a,b;Range(false,out a,out b);
            double peak=1,total=0;
            foreach(var c in page.Cells){total+=c.Tokens??0;peak=Math.Max(peak,cumulative?total:c.Tokens??0);}
            total=0;
            var colors=new[]{Color.FromArgb(25,74,114),Color.FromArgb(17,97,163),Color.FromArgb(13,122,210),Color.FromArgb(44,149,240)};
            for(int i=0;i<page.Cells.Length;i++){
                var cell=page.Cells[i];var rect=Box(i);
                bool future=page.Edges[i]>DateTime.Now;
                double n=cell.Tokens??0;total+=n;if(cumulative)n=total;
                bool selected=page.Edges[i]>=a && page.Edges[i]<b;
                var color=n<=0?track:colors[Math.Min(3,(int)(4*Math.Sqrt(n/peak)))];
                if(!future)Block(g,rect,color,Math.Min(5,rect.Height/4));
                if(hot==i||selected)Block(g,rect,hot==i?ink:accent,Math.Min(5,rect.Height/4),true);
                string label=mode==0?i.ToString("00"):mode==3?page.Edges[i].ToString("MMM",Dates.Ru).TrimEnd('.'):
                    mode==4?page.Edges[i].Year.ToString():(i+1).ToString();
                int top=(int)Math.Round(rect.Top);
                TextAt(g,label,(int)Math.Round(rect.Left),top,(int)Math.Round(rect.Width),(int)Math.Round(rect.Height),
                    future?Color.FromArgb((muted.R+card.R*2)/3,(muted.G+card.G*2)/3,(muted.B+card.B*2)/3):n>0?Color.White:muted,false,true,mode==0||mode==2||Reduce>2);
                if(cell.Reset.HasValue && !future)Star(g,rect.Right-1.4f,rect.Top+1.7f,4.7f);
            }
            Range(true,out a,out b);
            var stat=book.Sum(a,b,mode==0);
            string labelRange=ActivityPage.Label(a,b,mode);
            int y=Foot;
            Block(g,new RectangleF(8,y,234,77),track,6);
            if(selecting&&!first.HasValue && (hot<0||hot>=page.Cells.Length)){
                TextAt(g,"Выберите начало периода",17,y+6,218,21,ink,true);
                TextAt(g,"Затем нажмите последнюю ячейку.",17,y+28,218,18,muted);
                TextAt(g,"Можно листать календарь стрелками.",17,y+46,218,18,muted);
            }else DrawStats(g,stat,a,b,labelRange,y);
            Toggle(g,10,y+88,cumulative);
            TextAt(g,CumulativeLabel(),37,y+81,115,26,ink);
            Block(g,new RectangleF(155,y+82,86,24),selecting?segment:track,5);
            TextAt(g,selecting?(last.HasValue?"Снять выбор":"Отмена"):"Интервал",155,y+82,86,24,selecting?accent:ink,false,true);
        }
        void DrawStats(Graphics g,Usage stat,DateTime a,DateTime b,string labelRange,int y){
            bool multi=b.AddTicks(-1).Date!=a.Date;
            bool showReset=stat.Reset.HasValue && !(mode==0 && multi);
            if(showReset && multi && (mode<3 || mode==3 && b!=a.AddMonths(1)))
                labelRange=a.ToString("dd.MM.yy")+" – "+b.AddTicks(-1).ToString("dd.MM.yy");
            if(showReset && mode==1 && !multi)labelRange=a.ToString("d MMMM yyyy",Dates.Ru);
            TextAt(g,labelRange,17,y+2,showReset?127:218,19,ink,true);
            if(showReset){
                Star(g,151,y+12,5);
                TextAt(g,"Сброс "+(stat.Confirmed?"":"≈ ")+stat.Reset.Value.ToString(multi?"dd.MM":"HH:mm"),159,y+2,79,20,muted,false,false,true);
            }
            TextAt(g,"Токены",17,y+21,103,15,muted);
            TextAt(g,"В работе",134,y+21,97,15,muted);
            string count=stat.Tokens.HasValue?stat.Tokens.Value.ToString("N0",Dates.Ru):status.EndsWith("…")?"Загрузка…":"Нет данных";
            TextAt(g,count,17,y+35,114,19,ink,true);
            TextAt(g,stat.Millis>0?stat.Time:status.EndsWith("…")?"Загрузка…":"Нет замеров",134,y+35,99,19,ink,true);
            string note=stat.Limits!=""?stat.Limits:status!=""?status:book.Partial?"Данные неполные":"Нет замеров лимита";
            TextAt(g,note,17,y+54,217,19,muted);
        }
    }
}
