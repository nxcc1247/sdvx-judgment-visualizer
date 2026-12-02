using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace VoltexScope {
    // Short entrance and exit animations, so panels and dialogs do not pop into place. Progress comes from a
    // stopwatch read on a UI timer; nothing sleeps. With Windows animation effects turned off, changes apply at once.
    internal static class Motion {
        sealed class Run {
            public Timer Timer;public Stopwatch Clock;public int Duration;public bool Exit;
            public Action<double> Step;public Action Done;
        }
        static readonly Dictionary<object,Run> running=new Dictionary<object,Run>();

        internal static bool Allowed {get{return SystemInformation.UIEffectsEnabled;}}
        internal static bool IsRunning(object key){return running.ContainsKey(key);}

        // Calls step with an eased progress from 0 to 1 over the duration, then done. Entrances decelerate into
        // place; exits accelerate away. A new animation under the same key first completes the previous one.
        internal static void Play(object key,int duration,bool exit,Action<double> step,Action done){
            Stop(key,true);
            if(!Allowed || duration<=0){step(1);if(done!=null)done();return;}
            var run=new Run{Timer=new Timer{Interval=15},Clock=Stopwatch.StartNew(),Duration=duration,Exit=exit,Step=step,Done=done};
            running[key]=run;
            run.Timer.Tick+=delegate{
                double t=Math.Min(1,run.Clock.Elapsed.TotalMilliseconds/run.Duration);
                run.Step(Ease(t,run.Exit));
                if(t>=1)Stop(key,false);
            };
            step(0);run.Timer.Start();
        }
        // Ends the animation under key; complete jumps it to its final state first.
        internal static void Stop(object key,bool complete){
            Run run;if(!running.TryGetValue(key,out run))return;
            running.Remove(key);run.Timer.Stop();run.Timer.Dispose();
            if(complete)run.Step(1);
            if(run.Done!=null)run.Done();
        }
        static double Ease(double t,bool exit){
            if(exit)return t*t;
            t=1-t;return 1-t*t*t;
        }

        // Fades a dialog in when it first appears.
        internal static void FadeIn(Form form,int duration=180){
            if(!Allowed)return;
            form.Opacity=0;
            form.Shown+=delegate{Play(form,duration,false,t=>{if(!form.IsDisposed)form.Opacity=t;},null);};
            form.FormClosed+=delegate{Stop(form,false);};
        }
    }
}
