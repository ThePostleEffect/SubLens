using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SubLens;

internal sealed class Watch
{
    readonly Func<string,CancellationToken,Task<string>> translate;
    readonly Action<string> display;
    readonly Action<Reading>? locate;
    readonly Dictionary<string,string> cache = new();
    public Watch(Func<string,CancellationToken,Task<string>> translate, Action<string> display, Action<Reading>? locate=null)
    {
        this.translate = translate;
        this.display = display;
        this.locate = locate;
    }

    public static bool Same(string a, string b)
    {
        if (a == b) return true;
        if (a.Length == 0 || b.Length == 0) return false;
        // Blink suppression is conservative, so a change to a short word, digit or name still counts.
        static string Fold(string s) => Regex.Replace(s, @"[\s""'“”‘’.,。!！?？…-]", "").ToLowerInvariant();
        return Fold(a) == Fold(b);
    }

    public async Task Run(Func<Reading> sample, CancellationToken ct, int period = 155)
    {
        string last = "", pending = "";
        Reading geometry=Reading.Empty;
        int missing = 0, streak = 0;
        Task<string>? job = null;
        CancellationTokenSource? request = null;
        void CancelRequest()
        {
            request?.Cancel();
            request?.Dispose();
            request = null;
            if (job != null) _ = job.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            job = null;
        }
        void Publish(string s)
        {
            ct.ThrowIfCancellationRequested();
            if (cache.Count >= 160) cache.Clear();
            cache[last] = s;
            display(s);
        }
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var started = Stopwatch.GetTimestamp();
                Reading r = sample();
                ct.ThrowIfCancellationRequested();
                if (r.Text.Length == 0)
                {
                    streak = 0;
                    if (++missing >= 2 && last.Length != 0)
                    {
                        CancelRequest();
                        last = "";
                        display("");
                    }
                }
                else
                {
                    missing = 0;
                    if (Same(r.Text, last))
                    {
                        streak = 0;
                        if (locate!=null && ScanBand.Moved(geometry.Rows,r.Rows))
                        {
                            geometry=r;
                            locate(r);
                            display(cache.TryGetValue(last,out var answer)?answer:" ");
                        }
                    }
                    else
                    {
                        streak = Same(r.Text, pending) ? streak + 1 : 1;
                        pending = r.Text;
                        if (streak >= 2 || (r.Confidence >= .89 && r.Text.Length >= 2))
                        {
                            CancelRequest();
                            last = r.Text;
                            geometry=r;
                            locate?.Invoke(r);
                            streak = 0;
                            if (cache.TryGetValue(last, out var answer)) display(answer);
                            else
                            {
                                // Repair the original letters while translation is in flight.
                                display(" ");
                                request = CancellationTokenSource.CreateLinkedTokenSource(ct);
                                job = translate(last,request.Token);
                            }
                        }
                    }
                }
                // Each request belongs to the most recently accepted line. Never replay a backlog.
                int wait = Math.Max(5, period - (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                var tick = Task.Delay(wait,ct);
                if (job != null && missing == 0 && streak == 0 && await Task.WhenAny(job,tick) == job)
                {
                    Publish(await job);
                    job = null;
                    request!.Dispose();
                    request = null;
                }
                await tick;
            }
        }
        finally { CancelRequest(); }
    }
}

