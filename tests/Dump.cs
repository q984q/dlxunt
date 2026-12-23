// Печатает результаты ядра C# для сверки с docs/core.js (см. tests/compare.js).
using System.Collections.Generic;
using System.Globalization;
using LightCalc;

static class Dump
{
    public static IEnumerable<string> Lines()
    {
        var lib = Luminaire.Samples();
        var areas = new List<Area>();
        foreach (var n in Norms.All) areas.Add(Norms.CreateArea(n));
        var shape = Norms.CreateArea(Norms.All[0]);
        Geometry.SetOutline(shape, new List<V3> { new V3(0, 0, 0), new V3(12, 0, 0), new V3(12, 4, 0), new V3(4, 4, 0), new V3(4, 10, 0), new V3(0, 10, 0) });
        shape.name = "shape"; shape.roof = Roof.Gable; shape.ridgeHeight = 4.5; shape.mountHeight = 4;
        shape.obstacles.Add(new Obstacle { name = "o", min = new V3(1, 1, 0), max = new V3(2, 3, 2) });
        areas.Add(shape);
        foreach (var a in areas)
        {
            var r = Designer.AutoPlace(a, lib);
            var obj = r.objects.Count > 0 ? r.objects[0].average : 0;
            yield return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2:0.000}|{3:0.0000}|{4:0.000}|{5:0.000}", a.name, a.fixtures.Count, r.average, r.uniformity, r.ugr, obj);
        }
    }
}
