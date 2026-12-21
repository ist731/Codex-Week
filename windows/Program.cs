using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Codex Week")]
[assembly: AssemblyDescription("Индикатор лимитов Codex")]
[assembly: AssemblyProduct("Codex Week")]
[assembly: AssemblyVersion("1.7.6.0")]

namespace CodexWeek {
    static class Program {
        [STAThread] static void Main(string[] args){
            Bar.DpiAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using(var gate=new Mutex(true,@"Local\CodexWeek.Running",out first))
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CodexWeek.Open")){
                Guid updateId=Guid.Empty;
                bool updated=args.Length==2 && args[0]=="--after-update" && Guid.TryParseExact(args[1],"N",out updateId);
                if(!first){
                    if(!updated){signal.Set();return;}
                    try {if(!gate.WaitOne(10000))return;} catch(AbandonedMutexException){}
                }
                if(updated) CleanupAfterRestart(updateId);
                try { using(var app=new Controller(signal)) Application.Run(app); }
                finally{gate.ReleaseMutex();}
            }
        }
        static async void CleanupAfterRestart(Guid updateId){
            try { await PendingUpdate.RemoveBackupAsync(Application.ExecutablePath,updateId); }
            catch(Exception) { /* Cleanup must never prevent startup. */ }
        }
    }

    sealed partial class Controller:ApplicationContext {
        readonly Layer meter=new Layer();
        readonly Flyout panel;
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
        readonly EventWaitHandle open;
        readonly Func<bool,Snapshot> readSnapshot;
        readonly Func<ResetAttempt,Outcome> sendReset;
        readonly Func<Bar.Slot> locate;
        readonly bool updatesEnabled;
        bool checkingUpdate;
        PendingUpdate pendingUpdate;
        DateTimeOffset nextUpdate=DateTimeOffset.UtcNow.AddSeconds(30);
        Bar.Slot slot;
        bool light,hovering,closed,shown;
        DateTimeOffset checkBar,checkLight,due,entered,lastOver,keep,noticeUntil,hideAt;
        DateTimeOffset Now {get{return DateTimeOffset.UtcNow;}}
        const int Minutes=3;
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        internal Controller(EventWaitHandle signal,Func<bool,Snapshot> read=null,Func<Bar.Slot> findBar=null,Func<ResetAttempt,Outcome> reset=null) {
            open=signal;
            updatesEnabled=read==null;
            panel=new Flyout();
            if(read==null) panel.Options=Appearance.Load();
            panel.SettingsChanged+=delegate(bool save){
                if(!panel.Options.Activity && activityOwner!=null)ClearActivity();
                if(save && read==null && !panel.Options.Save())
                    MessageBox.Show(panel,"Не удалось сохранить настройки.","Codex Week");
                Render();
            };
            readSnapshot=read??Api.Read;
            sendReset=reset??Api.Redeem;
            locate=findBar??delegate{return Bar.Locate(false);};
            meter.PointerChanged+=delegate{Tick();};
            meter.Clicked+=delegate{
                if(panel.Expanded && panel.Visible) Dismiss();
                else Expand();
            };
            panel.KeyDown+=delegate(object o,KeyEventArgs e){
                if(e.KeyCode==Keys.Escape){if(panel.Configuring)panel.Configure(false);else if(panel.Confirming) Cancel();else Dismiss(); e.Handled=true;}
                if(e.KeyCode==Keys.F5 && !panel.Configuring && !panel.Confirming && !panel.Busy) Read(false);
            };
            panel.Deactivate+=delegate{
                if(!closed && panel.Visible && panel.Expanded && !panel.Activity.Saving && !meter.Bounds.Contains(Cursor.Position)) Dismiss();
            };
            panel.FormClosing+=delegate(object sender,FormClosingEventArgs e){
                // Alt+F4 closes the flyout, but the next click must be able to reopen it.
                if(!closed && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Dismiss();}
            };
            panel.Reload+=delegate{Read(false);};
            panel.RequestReset+=delegate{Read(true);};
            panel.CancelReset+=Cancel;
            panel.Commit+=Commit;
            panel.Quit+=delegate{if(!panel.Writing) ExitThread();};
            timer.Interval=50;timer.Tick+=delegate{Tick();};timer.Start();
        }
        CancellationTokenSource activityJob;
        ActivityReader activityCache;
        string activityOwner;
        DateTimeOffset nextActivity;
        void ClearActivity(){
            if(activityJob!=null){activityJob.Cancel();activityJob=null;}
            activityCache=null;activityOwner=null;nextActivity=DateTimeOffset.MinValue;
            if(!closed)panel.Activity.Data(null,"Загрузка…");
        }
        async void RefreshActivity(string account){
            var job=new CancellationTokenSource();
            activityJob=job;
            activityOwner=account;
            var reader=activityCache??(activityCache=new ActivityReader());
            try{
                var book=await Task.Run(()=>Api.Profile(account));
                if(job.IsCancellationRequested||closed)return;
                if(panel.Activity.Empty)panel.Activity.Data(book.DailyOnly(),"Читаем локальные счётчики…");
                var home=Environment.GetEnvironmentVariable("CODEX_HOME");
                if(string.IsNullOrWhiteSpace(home))home=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
                await Task.Run(delegate{
                    reader.Read(home,account,book,job.Token);
                    ActivityReader.ConfirmedMarks(account,book);
                });
                if(!job.IsCancellationRequested&&!closed){
                    panel.Activity.Data(book,"");
                    nextActivity=Now.AddMinutes(3);
                }
            }catch(Exception){
                if(!job.IsCancellationRequested&&!closed){
                    panel.Activity.Data(null,"Нет данных о расходе");
                    nextActivity=Now.AddMinutes(1);
                }
            }finally{
                if(activityJob==job)activityJob=null;
                job.Dispose();
            }
        }
        void Dismiss(){
            if(panel.Activity.Saving)return;
            if(!panel.Visible)return;
            panel.Expanded=false;panel.Configuring=false;panel.Confirming=false;panel.Preparing=false;panel.Hide();
            Render();
        }
        void Cancel(){
            panel.Confirming=false;Render();
            panel.RefreshButton.Focus();
        }
        void Expand(){
            if(slot==null || slot.Covered || !meter.Visible)return;
            panel.Expanded=true;shown=true;
            ShowPanel();
            panel.Activate(); SetForegroundWindow(panel.Handle);
            panel.RefreshButton.Focus();
            Render();
        }
        void ShowPanel(){
            if(slot==null || slot.Covered || !meter.Visible)return;
            panel.LayoutAt(meter.Bounds,slot,light);
            if(!panel.Visible)panel.Show();
            lastOver=Now;
        }
        void Render(){
            if(closed || slot==null || slot.Covered)return;
            var week=panel.Week;
            var five=panel.Hours;
            var now=Now;
            int? value=week==null || !week.Usable(now)?(int?)null:week.Remaining;
            int? hours=five==null || !five.Usable(now)?(int?)null:five.Remaining;
            meter.Display(slot,value,light,hovering||panel.Expanded,hours,panel.Balance);
            if(panel.Visible) panel.LayoutAt(meter.Bounds,slot,light);
        }
        async void CheckUpdate(){
            checkingUpdate=true;
            try{
                pendingUpdate=await Task.Run(delegate{return Release.Check();});
                nextUpdate=Now.AddHours(6);
            } catch(Exception) { nextUpdate=Now.AddHours(1); }
            finally { checkingUpdate=false; }
        }
        bool ApplyUpdate(){
            var update=pendingUpdate;pendingUpdate=null;
            try {
                update.Install(Application.ExecutablePath,delegate(string path,Guid id){
                    var info=new System.Diagnostics.ProcessStartInfo(path,"--after-update "+id.ToString("N")){
                        UseShellExecute=false,WorkingDirectory=System.IO.Path.GetDirectoryName(path)
                    };
                    using(var child=System.Diagnostics.Process.Start(info)){
                        if(child==null)throw new InvalidOperationException();
                    }
                });
                return true;
            } catch(Exception) {
                Report("Не удалось обновить приложение. Проверьте права на папку.");
                nextUpdate=Now.AddHours(6);return false;
            }
        }
        bool inTick;
        DateTimeOffset? absentSince;
        DateTimeOffset lastTick;
        void Tick(){
            if(closed || inTick)return;
            inTick=true;
            try{
                var now=Now;
                if(lastTick>now.AddSeconds(1)){
                    // A wall-clock correction must not postpone future polls.
                    checkBar=checkLight=due=hideAt=keep=noticeUntil=now;
                    absentSince=null;
                }
                lastTick=now;
                if(now>=checkBar){
                    checkBar=now.AddMilliseconds(1200);
                    var next=locate();
                    // A child is composited with the taskbar. A maximized foreground
                    // window need not trigger any visibility changes in our process.
                    if(next!=null && meter.AttachedTo(next.Hwnd))next.Covered=false;
                    // Shell changes may return a transient missing/covered taskbar.
                    if((next==null || next.Covered) && slot!=null && !slot.Covered){
                        if(!absentSince.HasValue)absentSince=now;
                        if((now-absentSince.Value).TotalMilliseconds<350){
                            next=slot;checkBar=now.AddMilliseconds(120);
                        }
                    }else absentSince=null;
                    bool redraw=slot==null || next==null || slot.RightEdge(meter.Width)!=next.RightEdge(meter.Width) || slot.Scale!=next.Scale ||
                        slot.Taskbar!=next.Taskbar || slot.Hwnd!=next.Hwnd || slot.Covered!=next.Covered;
                    slot=next;
                    if(now>=checkLight){
                        checkLight=now.AddSeconds(10);
                        bool theme=Paint.Light();if(theme!=light){light=theme;redraw=true;}
                    }
                    if(slot==null || slot.Covered) {Dismiss();meter.Hide();}
                    else {
                        if(redraw || !meter.Visible) Render();
                        meter.EnsureOrder(slot.Hwnd);
                    }
                }
                if(open.WaitOne(0)) Expand();
                if(updatesEnabled && panel.Options.Activity){
                    var account=panel.Data==null?null:panel.Data.Account;
                    if(activityOwner!=null && activityOwner!=account)ClearActivity();
                    if(panel.ShowActivity && panel.Visible && !panel.Busy && !panel.Activity.Saving && activityJob==null){
                        if(account==null && activityOwner==null){
                            if(nextActivity<=now){panel.Activity.Data(null,"Нет данных аккаунта");nextActivity=now.AddSeconds(5);}
                        }else if(account!=null && (nextActivity<=now||nextActivity>now.AddMinutes(3)))RefreshActivity(account);
                    }
                }
                if(updatesEnabled && !checkingUpdate && !panel.Visible && !panel.Busy && !panel.Writing &&
                   !panel.Confirming && !panel.Preparing && !hovering){
                    if(pendingUpdate!=null){
                        if(ApplyUpdate()){ExitThread();return;}
                    }else if(now>=nextUpdate || nextUpdate>now.AddHours(6).AddSeconds(1)) CheckUpdate();
                }
                if(!panel.Busy && panel.Data!=null &&
                   (panel.Data.Stale(now) || (panel.Confirming && panel.Data.Expires<=now))){
                    panel.Confirming=false;
                    panel.Data=panel.Data.Cached(now);due=now;
                    Render();
                }
                if(panel.Notice.Length>0 && now>noticeUntil && !panel.Busy){
                    panel.Notice="";Render();
                }
                if(!panel.Busy && !panel.Confirming && now>=due)Read(false);
                if(slot==null || !meter.Visible){timer.Interval=600;return;}
                var cursor=Cursor.Position;
                bool over=meter.HitTest(cursor);
                bool inside=panel.Visible && panel.Bounds.Contains(cursor);
                if(over!=hovering){
                    hovering=over;
                    if(over)entered=now;
                    Render();
                }
                if(over || inside)lastOver=now;
                if(!panel.Expanded){
                    if(!panel.Visible && over && !shown && (now-entered).TotalMilliseconds>=550){
                        shown=true;hideAt=now.AddSeconds(5);ShowPanel();
                    }
                    if(panel.Visible && !inside && !panel.Busy && now>keep && (now>=hideAt || (!over && (now-lastOver).TotalMilliseconds>470)))Dismiss();
                }
                timer.Interval=panel.Visible||over?90:550;
            } finally{inTick=false;}
        }
        void Report(string text){
            panel.Notice=text;noticeUntil=Now.AddSeconds(30);
        }
        async Task Fetch(bool detail,bool allowLastGood){
            Snapshot fresh=null;
            string error="";
            try{
                fresh=await Task.Run(delegate{return readSnapshot(detail);});
                if(!fresh.HasData) error="Нет данных о лимитах";
            } catch(InvalidOperationException){error="Проверьте установку Codex";}
              catch(Exception){error="Нет связи с Codex";}
            if(closed)return;
            var old=panel.Data;
            // Cache only for transport failures. A valid response with no weekly
            // window, an account change, or a reset must supersede the old data.
            if(fresh==null && allowLastGood && old!=null){
                panel.Data=old.Cached(Now);
            }else{
                panel.Data=fresh;panel.Updated=Now;
            }
            if(activityOwner!=null && (panel.Data==null || panel.Data.Account!=activityOwner))ClearActivity();
            panel.Error=error;
            due=Now.AddSeconds(error.Length==0?Minutes*60:60);
            if(panel.Data!=null)due=panel.Data.NextCheck(due);
        }
        async void Read(bool prepare){
            if(panel.Busy || panel.Confirming || closed)return;
            if(panel.ShowActivity && !prepare)nextActivity=DateTimeOffset.MinValue;
            string before=panel.Data==null?null:panel.Data.Account;
            panel.Busy=true;panel.Preparing=prepare;panel.Notice="";
            if(panel.Visible) panel.LayoutAt(meter.Bounds,slot,light);
            await Fetch(prepare,true);
            if(closed)return;
            if(prepare && panel.Preparing && panel.Expanded && panel.Visible){
                if(before!=null && panel.Data!=null && panel.Data.Account!=before && panel.Error.Length==0)
                    Report("Аккаунт изменился. Проверьте лимиты перед сбросом.");
                else if(panel.Data!=null && panel.Data.CanReset)panel.Confirming=true;
                else if(panel.Data!=null) Report(panel.Data.Available==0?"Нет доступных сбросов.":"Сейчас сброс недоступен.");
            }
            panel.Busy=false;panel.Preparing=false;
            if(!panel.Expanded && panel.Visible)keep=Now.AddSeconds(1.5);
            Render();
            if(panel.Confirming)panel.BackButton.Focus();
        }
        async void Commit(){
            if(closed || !panel.Confirming || !panel.Visible || !panel.Expanded || panel.Busy ||
                panel.Data==null || !panel.Data.CanReset)return;
            if(panel.Data.Stale(Now) || panel.Data.Expires<=Now){
                panel.Confirming=false;Read(false);return;
            }
            var attempt=new ResetAttempt(panel.Data);
            panel.Busy=true;panel.Writing=true;panel.Confirming=false;panel.Notice="";
            Render();
            Outcome outcome;
            try{outcome=await Task.Run(delegate{return sendReset(attempt);});}
            catch{outcome=Outcome.Failed;}
            if(closed)return;
            panel.Writing=false;
            if(outcome==Outcome.Reset && panel.Options.Activity){
                ActivityReader.Record(panel.Data.Account,Now);
                nextActivity=DateTimeOffset.MinValue;
            }
            if(panel.Visible) panel.LayoutAt(meter.Bounds,slot,light);
            // Always read again. Never infer a new percentage from a write result.
            await Fetch(false,false);
            if(closed)return;
            panel.Busy=false;
            switch(outcome){
                case Outcome.Reset: Report("Лимиты сброшены. Использован 1 сброс.");break;
                case Outcome.Empty: Report("Нет доступных сбросов.");break;
                case Outcome.Nothing: Report("Сейчас нет лимитов для сброса.");break;
                case Outcome.Changed: Report("Данные изменились. Сброс отменён.");break;
                case Outcome.Unknown: Report("Нет подтверждения от Codex. Проверьте остаток перед повтором.");break;
                default: Report("Не удалось проверить доступность. Сброс не отправлен.");break;
            }
            Render();
        }
        protected override void Dispose(bool disposing){
            if(disposing && !closed) {
                closed=true;ClearActivity();timer.Stop();timer.Dispose();panel.Dispose();meter.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
