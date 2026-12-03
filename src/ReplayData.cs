using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace VoltexScope {
    internal enum ReviewGroup {Problem,Near,Error,Action}

    internal sealed class ReviewRow {
        public double Time;
        public int Lane;
        public string Kind="",Note="";
        public Color KindColor,NoteColor;
    }

    // Whole-take summary for the replay page: judgement counts, timing tendency and the rows of the problem list.
    // Judgements follow the play-screen score: every chip and hold head; a missed head or an ERROR grade counts as ERROR.
    internal sealed class ReviewDigest {
        internal static readonly Color Gold=Color.FromArgb(255,214,74),NearBlue=Color.FromArgb(120,196,255),Red=Color.FromArgb(255,78,88),
            Early=Color.FromArgb(255,92,176),Late=Color.FromArgb(70,205,255),Orange=Color.FromArgb(255,160,60);
        public int Critical,SCritical,Near,Error,EarlyCount,LateCount;
        public bool Strict;
        public double? MeanOffset;
        public bool Judged,HasKeys;
        internal string CountsText {get{
            if(!Judged)return "";
            return (Strict?"S-CRITICAL "+SCritical+"，":"")+"CRITICAL "+Critical+"，NEAR "+Near+"，ERROR "+Error;
        }}
        public readonly List<ReviewRow> Problems=new List<ReviewRow>(),Nears=new List<ReviewRow>(),Errors=new List<ReviewRow>(),Actions=new List<ReviewRow>();
        // Deviation marks for the progress bar: hit time and offset in milliseconds.
        public readonly List<KeyValuePair<double,double>> Offsets=new List<KeyValuePair<double,double>>();
        public readonly List<double> ErrorTimes=new List<double>(),ProblemTimes=new List<double>();

        public List<ReviewRow> Rows(ReviewGroup group){
            return group==ReviewGroup.Problem?Problems:group==ReviewGroup.Near?Nears:group==ReviewGroup.Error?Errors:Actions;
        }

        internal static readonly ReviewDigest Empty=new ReviewDigest();

        internal static ReviewDigest Build(Chart chart,bool strict,bool review){
            var d=new ReviewDigest{Strict=strict};
            if(chart==null || !review)return d;
            d.HasKeys=chart.Keys.Count>0;
            double captureEnd=!d.HasKeys?0:chart.EndOfTake>0?chart.EndOfTake:chart.Keys[chart.Keys.Count-1].Time;
            double sum=0;int timed=0;
            foreach(var n in chart.Notes.Where(n=>!n.Segment && (chart.AutoTiming=="game"?(n.Chip || n.Tick):n.Lane<6 && !n.Tick)).OrderBy(n=>n.Time)){
                bool missed=d.HasKeys && chart.MissedHead(n,captureEnd);
                string grade=n.DisplayGrade(strict);
                if(missed || grade.StartsWith("ERROR")){
                    d.Error++;d.ErrorTimes.Add(n.Time);
                    string note=missed?"未按下":grade.Contains("MISS")?"MISS":n.Offset.HasValue?Offset(n.Offset.Value):"";
                    d.Errors.Add(new ReviewRow{Time=n.Time,Lane=n.Lane,Kind="ERROR",Note=note,KindColor=Red,NoteColor=UiSkin.Muted});
                    continue;
                }
                if(!n.Hit.HasValue)continue; // not judged in this record
                d.Judged=true;
                if(grade=="NEAR"){
                    d.Near++;
                    bool early=n.Offset.HasValue && n.Offset.Value<0;
                    if(n.Offset.HasValue){if(early)d.EarlyCount++;else d.LateCount++;}
                    d.Nears.Add(new ReviewRow{Time=n.Time,Lane=n.Lane,Kind="NEAR",Note=n.Offset.HasValue?Offset(n.Offset.Value):"",
                        KindColor=NearBlue,NoteColor=!n.Offset.HasValue?UiSkin.Muted:early?Early:Late});
                }else if(grade=="S-CRITICAL"){d.SCritical++;}
                else if(grade=="CRITICAL"){d.Critical++;}
                if(n.Chip && n.Offset.HasValue){sum+=n.Offset.Value;timed++;d.Offsets.Add(new KeyValuePair<double,double>(n.Hit.Value,n.Offset.Value));}
            }
            if(d.Error>0)d.Judged=true;
            if(timed>0)d.MeanOffset=sum/timed;
            if(chart.AutoTiming!="game")foreach(var m in chart.ReplayChain.LasersBetween(double.MinValue,double.MaxValue).Where(o=>!o.Hit)){
                d.Error++;d.Judged=true;d.ErrorTimes.Add(m.Time);
                d.Errors.Add(new ReviewRow{Time=m.Time,Lane=m.Lane,Kind="ERROR",Note="激光漏扭",KindColor=Red,NoteColor=UiSkin.Muted});
            }
            d.Errors.Sort((a,b)=>a.Time.CompareTo(b.Time));
            foreach(var a in chart.Actions){
                var row=new ReviewRow{Time=a.Time,Lane=a.Lane,KindColor=a.Problem?Orange:Color.FromArgb(220,228,232),NoteColor=UiSkin.Muted};
                if(a.Problem){
                    row.Kind=ProblemKind(a);row.Note=ProblemNote(a);
                    d.Problems.Add(new ReviewRow{Time=row.Time,Lane=row.Lane,Kind=row.Kind,Note=row.Note,KindColor=row.KindColor,NoteColor=row.NoteColor});
                    d.ProblemTimes.Add(a.Time);
                }else{row.Kind=a.Down?"按下":"松开";row.Note=Plain(a.Label);}
                d.Actions.Add(row);
            }
            return d;
        }
        static string Offset(double ms){
            if(Math.Abs(ms)<.5)return "0 ms";
            return (ms<0?"EARLY ":"LATE ")+Math.Abs(ms).ToString("0",CultureInfo.InvariantCulture)+" ms";
        }
        static string ProblemKind(KeyAction a){
            switch(a.Marker){
                case "多按":return "多按";
                case "疑似错轨":return "疑似错轨";
                case "早松":return "长条早松";
                case "中途按下":return "中途按下";
                default:return Plain(a.Label);
            }
        }
        static string ProblemNote(KeyAction a){
            switch(a.Marker){
                case "多按":return "附近没有可判定的音符";
                case "疑似错轨":{int i=a.Label.IndexOf("邻近",StringComparison.Ordinal);return i>=0?a.Label.Substring(i):"";}
                case "早松":return a.TargetTime.HasValue?"早于尾端 "+((a.TargetTime.Value-a.Time)*1000).ToString("0",CultureInfo.InvariantCulture)+" ms":"";
                case "中途按下":return "长条进行中按下";
                default:return "";
            }
        }
        // Labels from the key model are joined with a middle dot; the page shows them as plain phrases.
        static string Plain(string label){return (label??"").Replace(" · ","，").Replace("·","，").Trim();}
    }
}
