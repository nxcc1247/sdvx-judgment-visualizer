using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace VoltexScope {
    // Calls its subscribers on the UI thread once per display refresh, so animations move at the screen's own rate
    // (a WinForms timer stops near 64 Hz). A background thread waits for the compositor (DwmFlush) and posts a tick.
    // The next tick is posted only after the message queue has drained once (Application.Idle), so painting, input
    // and timers always run between ticks.
    internal static class DisplayClock {
        const int WM_TICK=0x8000+0x51; // WM_APP + 0x51
        static readonly List<Action> subscribers=new List<Action>();
        static readonly AutoResetEvent wake=new AutoResetEvent(false);
        static TickWindow window;
        static IntPtr target;
        static volatile bool active;
        static int state;    // 0 free, 1 tick posted, 2 tick handled and waiting for the queue to drain
        static long handled; // Stopwatch timestamp of the last handled tick

        // UI thread only. Adding a subscriber twice keeps one entry.
        internal static void Add(Action tick){
            if(subscribers.Contains(tick))return;
            subscribers.Add(tick);
            if(window==null){
                window=new TickWindow();target=window.Handle;
                Application.Idle+=delegate{Interlocked.CompareExchange(ref state,0,2);};
                new Thread(Run){Name="Voltex animation clock",IsBackground=true}.Start();
            }
            active=true;wake.Set();
        }
        internal static void Remove(Action tick){
            subscribers.Remove(tick);
            if(subscribers.Count==0)active=false;
        }
        static void Run(){
            var cadence=new FrameCadence();
            while(true){
                if(!active){wake.WaitOne();continue;}
                long stamp=Stopwatch.GetTimestamp();
                if(DwmFlush()!=0 || Stopwatch.GetTimestamp()-stamp<Stopwatch.Frequency/5000)wake.WaitOne(4);
                if(!active)continue;
                // a native modal loop (moving or sizing the window, a message box) never raises Idle; release after 100 ms
                if(Volatile.Read(ref state)==2 && Stopwatch.GetTimestamp()-Interlocked.Read(ref handled)>Stopwatch.Frequency/10)
                    Interlocked.CompareExchange(ref state,0,2);
                if(Volatile.Read(ref state)!=0 || !cadence.Due(Stopwatch.GetTimestamp()) || Interlocked.CompareExchange(ref state,1,0)!=0)continue;
                if(!PostMessage(target,WM_TICK,IntPtr.Zero,IntPtr.Zero))Interlocked.Exchange(ref state,0);
            }
        }
        static void Tick(){
            Interlocked.Exchange(ref handled,Stopwatch.GetTimestamp());
            Interlocked.Exchange(ref state,2);
            foreach(var tick in subscribers.ToArray())if(subscribers.Contains(tick))tick();
        }
        // A message-only window on the UI thread receives the ticks.
        sealed class TickWindow : NativeWindow {
            internal TickWindow(){CreateHandle(new CreateParams{Parent=(IntPtr)(-3)});} // HWND_MESSAGE
            protected override void WndProc(ref Message m){
                if(m.Msg==WM_TICK){Tick();return;}
                base.WndProc(ref m);
            }
        }
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    }

    // Short entrance and exit animations, so panels and dialogs do not pop into place. Progress comes from a
    // stopwatch read on each display refresh; nothing sleeps. With Windows animation effects turned off, changes apply at once.
    internal static class Motion {
        sealed class Run {
            public Stopwatch Clock;public int Duration;public bool Exit;
            public Action<double> Step;public Action Done;
        }
        static readonly Dictionary<object,Run> running=new Dictionary<object,Run>();
        static readonly Action frame=Frame;

        internal static bool Allowed {get{return SystemInformation.UIEffectsEnabled;}}
        internal static bool IsRunning(object key){return running.ContainsKey(key);}

        // Calls step with an eased progress from 0 to 1 over the duration, then done. Entrances decelerate into
        // place; exits accelerate away. A new animation under the same key first completes the previous one.
        internal static void Play(object key,int duration,bool exit,Action<double> step,Action done){
            Stop(key,true);
            if(!Allowed || duration<=0){step(1);if(done!=null)done();return;}
            running[key]=new Run{Clock=Stopwatch.StartNew(),Duration=duration,Exit=exit,Step=step,Done=done};
            step(0);DisplayClock.Add(frame);
        }
        // Ends the animation under key; complete jumps it to its final state first.
        internal static void Stop(object key,bool complete){
            Run run;if(!running.TryGetValue(key,out run))return;
            running.Remove(key);
            if(running.Count==0)DisplayClock.Remove(frame);
            if(complete)run.Step(1);
            if(run.Done!=null)run.Done();
        }
        static void Frame(){
            foreach(var pair in running.ToArray()){
                Run run;
                if(!running.TryGetValue(pair.Key,out run) || run!=pair.Value)continue; // stopped by an earlier step
                double t=Math.Min(1,run.Clock.Elapsed.TotalMilliseconds/run.Duration);
                run.Step(Ease(t,run.Exit));
                if(t>=1)Stop(pair.Key,false);
            }
        }
        static double Ease(double t,bool exit){
            if(exit)return t*t;
            t=1-t;return 1-t*t*t;
        }

        // Fades a dialog in when it first appears. The dialog and its controls paint once while it is still transparent,
        // and the fade starts after that: a game-styled dialog's first paint (textures, cached backdrop) takes longer than
        // the fade itself and would otherwise use it up, so the dialog would simply pop in.
        internal static void FadeIn(Form form,int duration=180){
            if(!Allowed)return;
            form.Opacity=0;
            form.Shown+=delegate{
                RedrawWindow(form.Handle,IntPtr.Zero,IntPtr.Zero,0x1|0x100|0x80); // RDW_INVALIDATE | RDW_UPDATENOW | RDW_ALLCHILDREN
                Play(form,duration,false,t=>{if(!form.IsDisposed)form.Opacity=t;},null);
            };
            form.FormClosed+=delegate{Stop(form,false);};
        }
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr hwnd,IntPtr rect,IntPtr region,uint flags);
    }
}
