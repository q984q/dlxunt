using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using LightCalc;

static class Program
{
    static int failed;

    static void Check(string name, bool ok, string info = "")
    {
        Console.WriteLine((ok ? "OK   " : "FAIL ") + name + "  " + info);
        if (!ok) failed++;
    }

    static void Near(string name, double got, double want, double rel)
    {
        Check(name, Math.Abs(got - want) <= Math.Abs(want) * rel + 1e-9, $"получено {got:0.###}, ожидалось {want:0.###}");
    }

    static int Main()
    {
        var lamb = Luminaire.Cosine("L", 1000, 10, 1, 0.1, 0.1);
        Near("поток ламбертовского источника", lamb.IntegratedFlux(), 1000, 0.002);

        var open = new Area { kind = AreaKind.Outdoor, length = 10, width = 10, workPlane = 0, maintenance = 1 };
        var f = new Fixture { position = new V3(5, 5, 2), aim = new V3(5, 5, 0), luminaire = "L" };
        open.fixtures.Add(f);
        var s = new Scene(open, new[] { lamb });
        double i0 = 1000 / Math.PI;
        var up = new V3(0, 0, 1);
        Near("E под светильником = I/h^2", s.Illuminance(new V3(5, 5, 0), up), i0 / 4, 0.001);
        Near("E под углом 45° (закон косинуса в кубе)", s.Illuminance(new V3(7, 5, 0), up), i0 * Math.Pow(Math.Cos(Math.PI / 4), 4) / 4, 0.001);
        open.obstacles.Add(new Obstacle { min = new V3(4, 4, 0.9), max = new V3(6, 6, 1.1) });
        Check("препятствие даёт тень", s.Illuminance(new V3(5, 5, 0), up) == 0);
        open.obstacles.Clear();

        // Сохранение энергии: в замкнутой комнате с одинаковым rho средняя E = Ф / (A * (1 - rho))
        foreach (var rho in new[] { 0.0, 0.5, 0.8 })
        {
            var box = new Area { length = 5, width = 4, height = 3, rhoCeiling = rho, rhoFloor = rho, rhoWalls = rho, maintenance = 1 };
            box.fixtures.Add(new Fixture { position = new V3(2.5, 2, 2.5), aim = new V3(2.5, 2, 0), luminaire = "L" });
            var sc = new Scene(box, new[] { lamb });
            sc.Solve();
            double total = sc.patches.Sum(p => p.total * p.area), sArea = sc.patches.Sum(p => p.area);
            Near($"баланс энергии при rho={rho}", total / sArea, 1000 / (sArea * (1 - rho)), 0.04);
        }

        var ies = "IESNA:LM-63-2002\n[TEST] 1\nTILT=NONE\n1 1000 2.0 3 1 1 2 0.5 0.5 0\n1 1 20\n0 45 90\n0\n100 50 0\n";
        var a1 = PhotometryParser.Parse("a.ies", ies);
        Near("IES: множитель кандел", a1.Intensity(123, 0), 200, 1e-6);
        Near("IES: интерполяция", a1.Intensity(0, 22.5), 150, 1e-6);
        Check("IES: выше последнего угла - 0", a1.Intensity(0, 120) == 0);
        Near("IES: мощность", a1.watts, 20, 1e-6);
        var quad = "IESNA91\nTILT=NONE\n1 -1 1 2 3 1 2 0 0 0\n1 1 5\n0 90\n0 45 90\n10 0\n20 0\n30 0\n";
        var a2 = PhotometryParser.Parse("q.ies", quad);
        Near("IES: симметрия квадрантов C=270", a2.Intensity(270, 0), 30, 1e-6);
        Near("IES: симметрия квадрантов C=135", a2.Intensity(135, 0), 20, 1e-6);

        var ldt = new List<string> { "Firm", "1", "1", "1", "0", "3", "45", "", "Lum", "", "", "", "600", "600", "0", "600", "600", "0", "0", "0", "0", "100", "100", "1", "0", "1",
            "1", "LED", "4000", "4000", "80", "36" };
        ldt.AddRange(Enumerable.Repeat("0.5", 10));
        ldt.AddRange(new[] { "0", "0", "45", "90", "318", "225", "0" });
        var a3 = PhotometryParser.Parse("b.ldt", string.Join("\r\n", ldt));
        Near("LDT: кд/клм -> кд", a3.Intensity(200, 0), 1272, 1e-6);
        Near("LDT: поток", a3.flux, 4000, 1e-6);
        Near("LDT: мощность", a3.watts, 36, 1e-6);

        Near("индекс Гута по оси взгляда", Scene.Guth(0, 0), 1, 1e-9);

        var lib = Luminaire.Samples();
        var project = new Project { name = "Проверка" };
        foreach (var n in Norms.All)
        {
            var area = Norms.CreateArea(n);
            var w = Stopwatch.StartNew();
            var r = Designer.AutoPlace(area, lib);
            project.areas.Add(area);
            Check("автоподбор: " + n.name, r.Ok,
                $"Em={r.average:0}/{n.lux} U0={r.uniformity:0.00}/{n.uniformity} UGR={r.ugr:0.0}/{n.ugr} шт={area.fixtures.Count} {r.watts / 1000:0.0}кВт {w.ElapsedMilliseconds}мс");
        }
        var html = Report.Html(project, lib);
        Check("отчёт строится", html.Contains("</html>") && !html.Contains("NaN"), html.Length + " символов");

        Console.WriteLine(failed == 0 ? "Все проверки пройдены" : "Ошибок: " + failed);
        return failed == 0 ? 0 : 1;
    }
}
