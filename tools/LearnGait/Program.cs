// The four-legged units learn to run (see sim/Learning/GaitSchool.cs).
//
//   dotnet run -c Release --project tools/LearnGait -- [minutes] [walker|heavy] [top speed] [log file]
//
// The log can be watched while it runs: scenes/LearnLab.tscn, with -- --watch=<log file>.
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using LeftBelow.Sim.Learning;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
double minutes = args.Length > 0 ? double.Parse(args[0]) : 1;
bool heavy = args.Length > 1 && args[1] == "heavy";
var school = new GaitSchool(heavy, args.Length > 2 ? double.Parse(args[2]) : heavy ? 2.6 : 3.4);
string? log = args.Length > 3 ? args[3] : null;
if (log is not null) File.WriteAllText(log, $"{(heavy ? "heavy" : "walker")};{school.First.GallopSpeed}\n");

void Say(string who, Marks m) => Console.WriteLine($"{who}: {m.Score:F2}  {m.Fast:F2} m/s on average  falls {m.Falls}/{GaitSchool.Goes}  tilt {m.Tilt * 57.3:F0} deg  hardest push {m.Push:F1} x its weight");
Say("before", school.Mark(GaitSchool.Of(school.First)));
int threads = Math.Max(1, Environment.ProcessorCount - 6);
var clock = Stopwatch.StartNew();
while (clock.Elapsed.TotalMinutes < minutes && school.Spread > 0.004)
{
    SchoolClass c = school.Teach(threads);
    Marks b = c.Pupils[0].Marks;
    Console.WriteLine($"{c.Number,3}  {clock.Elapsed.TotalSeconds,5:F0} s  best {b.Score:F2}  {b.Fast:F2} m/s  tilt {b.Tilt * 57.3:F0}  push {b.Push:F1}   middle {c.Pupils[c.Pupils.Count / 2].Marks.Score:F2}  falls {c.Pupils.Sum(p => p.Marks.Falls)}  spread {c.Spread:F3}");
    if (log is not null) File.AppendAllText(log, c.Line() + "\n");
}
foreach (var (name, x) in new[] { ("best", school.Best), ("middle", school.Middle) })
{
    Say(name, school.Mark(x));
    Console.WriteLine("  " + school.Written(x));
}
