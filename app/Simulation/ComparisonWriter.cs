using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BoonOverlay
{
    // Keep the existing UI responsive. A newer selection supersedes work for a stale screen.
    internal sealed class ComparisonWriter
    {
        internal static string FileName => Path.Combine(Path.GetDirectoryName(Watcher.LogFile), "comparison.txt");
        readonly object gate = new object();
        CancellationTokenSource pending;
        internal static string[] Labels(IEnumerable<Advice> advice) => advice.Select(a => a?.Label).ToArray();

        internal static string Format(Sim.Comparison result, Func<string, string> title, string[] guide)
        {
            var s = new StringBuilder();
            s.AppendLine(L.Format("trial.header", result.Count, result.Seed));
            if (result.Current?.Score != null)
                s.AppendLine(L.Format("live.base", result.Current.Score.Value * 100) + " · " +
                    L.Format("live.duration", result.Current.Seconds, result.Current.Incoming));
            else if (result.Current?.Error != null)
                s.AppendLine(L.Get("live.noBase") + " (" + result.Current.Error + ")");
            for (int i = 0; i < result.Rows.Count; i++)
            {
                var r = result.Rows[i];
                var old = guide.ElementAtOrDefault(i) ?? L.Get("rank.none");
                var label = r.Id == null ? L.Get("rank.unread") : title(r.Id);
                if (!string.IsNullOrEmpty(r.Grade)) label += " [" + (GameIds.Grades.Contains(r.Grade) ? GameIds.Grade(r.Grade) : r.Grade) + "]";
                var next = r.Score.HasValue ? L.Format("trial.score", r.Rank, r.Score.Value * 100)
                    : L.Get("trial.unknown") + " (" + r.Error + ")";
                if (r.Score.HasValue && r.BurningDodge > 0)
                {
                    next += L.Format("trial.dodge", r.Dodge * 100);
                    if (r.BurningDodge > r.Dodge) next += L.Format("trial.burningDodge", r.BurningDodge * 100);
                }
                if (r.Score.HasValue) next += " · " + Advisor.Change(result.Current, r).Replace("\n", " · ");
                s.AppendLine(label + "   " + old + " → " + next);
            }
            if (result.FirstRoute != null) s.AppendLine(L.Get("trial.route") + result.FirstRoute);
            foreach (var note in result.Notes) s.AppendLine(L.Get("trial.assume") + note);
            return s.ToString();
        }

        internal static int Command(string[] args)
        {
            if (args.Length != 7) return 2;
            var file = args[3];
            if (!Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(file).Equals(Path.GetFullPath(args[2]), StringComparison.OrdinalIgnoreCase)) return 2;
            try
            {
                var db = GameEnvironment.Load(args[1]);
                var run = SaveReader.Read(args[2]);
                var cards = args.Skip(4).Select(s => s.Split(':')).ToArray();
                var ids = cards.Select(c => c[0]).ToArray();
                var grades = cards.Select(c => c.ElementAtOrDefault(1)).ToArray();
                var rules = Rules.Load();
                var guide = Advisor.Judge(rules, rules.Find(run), run, ids);
                var report = Sim.Compare(db, run, ids, grades);
                File.WriteAllText(file, Format(report, id => id, Labels(guide)), Encoding.UTF8);
                return report.Rows.Any(r => r.Score.HasValue) ? 0 : 1;
            }
            catch (Exception ex)
            {
                File.WriteAllText(file, L.Get("trial.unknown") + " (" + ex.Message + ")", Encoding.UTF8);
                return 1;
            }
        }

        internal Task<Sim.Comparison> Queue(GameEnvironment db, RunState snapshot, string[] ids,
            string[] rarities, string[] guide, Func<string,string> title, bool write)
        {
            var job = new CancellationTokenSource();
            lock (gate) { pending?.Cancel(); pending = job; }
            return Task.Run(() =>
            {
                try
                {
                    Sim.Comparison report;
                    try
                    {
                        if (db == null) throw new Sim.Unknown("GameEnvironment");
                        report = Sim.Compare(db, snapshot, ids, rarities, token: job.Token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        report = new Sim.Comparison();
                        foreach (var id in ids) report.Rows.Add(new Sim.Result { Id = id, Error = ex.Message });
                    }
                    if (write)
                    {
                        try
                        {
                            var text = Format(report, title, guide);
                            lock (gate)
                            {
                                job.Token.ThrowIfCancellationRequested();
                                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                                File.WriteAllText(FileName, DateTime.Now.ToString("s") + "  " + snapshot.Room + "  " +
                                    snapshot.Aspect + Environment.NewLine + text, Encoding.UTF8);
                            }
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    return report;
                }
                finally
                {
                    lock (gate) { if (pending == job) pending = null; job.Dispose(); }
                }
            });
        }
    }
}
