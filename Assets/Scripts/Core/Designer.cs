using System;
using System.Collections.Generic;

namespace LightCalc
{
    /// <summary>Автоматическая расстановка и нацеливание под требуемые Em и U0.</summary>
    public static class Designer
    {
        const int MaxFixtures = 600;

        public static Result AutoPlace(Area area, IList<Luminaire> library)
        {
            var scene = new Scene(area, library);
            var lum = scene.Find(area.luminaire);
            if (lum.flux <= 0) throw new ArgumentException("У светильника не задан световой поток");
            if (area.layout == Layout.Masts) return Aimed(scene, lum);
            return Ceiling(scene, lum);
        }

        /// <summary>Равномерный ряд светильников вниз: перебираем варианты по возрастанию количества.</summary>
        static Result Ceiling(Scene scene, Luminaire lum)
        {
            var a = scene.area;
            double h = Math.Min(a.mountHeight, a.height) - 0.02;
            if (h <= a.workPlane) throw new ArgumentException("Высота подвеса ниже расчётной плоскости");
            double maxFlux = a.targetLux * Geometry.PlanArea(a) / a.maintenance;
            var outline = Geometry.Outline(a);
            int estimate = (int)Math.Max(1, Math.Floor(maxFlux / lum.flux * 0.6));

            var options = new List<int[]>();
            for (int nx = 1; nx <= 40; nx++)
                for (int ny = 1; ny <= 40; ny++)
                {
                    int n = nx * ny;
                    double ratio = (a.length / nx) / (a.width / ny); // шаги по X и Y должны быть близки
                    if (n >= estimate && n <= MaxFixtures && ratio < 2.2 && ratio > 1 / 2.2) options.Add(new[] { nx, ny });
                }
            options.Sort((p, q) =>
            {
                int c = (p[0] * p[1]).CompareTo(q[0] * q[1]);
                if (c != 0) return c;
                return Skew(a, p).CompareTo(Skew(a, q));
            });

            var insets = new[] { 0.5, 0.35, 0.2 };
            Result best = null;
            List<Fixture> bestFixtures = null;
            double bestScore = double.MinValue;
            int attempts = 0;
            foreach (var o in options)
            {
                if (best != null && (o[0] * o[1] > 2 * bestFixtures.Count + 20 || attempts > 60)) break;
                Result r = null;
                // отступ крайнего ряда от стены в долях шага: 0.5 - обычная сетка, меньше - ярче края
                foreach (var inset in insets)
                {
                    a.fixtures.Clear();
                    for (int i = 0; i < o[0]; i++)
                        for (int j = 0; j < o[1]; j++)
                        {
                            double px = Position(i, o[0], a.length, inset), py = Position(j, o[1], a.width, inset);
                            if (!Geometry.Inside(outline, px, py)) continue;
                            // под скатной крышей светильник не выше потолка
                            var p = new V3(px, py, Math.Min(a.mountHeight, Geometry.CeilingAt(a, px, py)) - 0.02);
                            a.fixtures.Add(new Fixture { position = p, aim = new V3(p.x, p.y, 0), luminaire = lum.name });
                        }
                    if (a.fixtures.Count == 0) continue;
                    r = scene.Calculate();
                    attempts++;
                    if (r.luxOk && r.uniformityOk && r.ugrOk) return r;
                    double score = Math.Min(1, r.average / a.targetLux) * 10 + Math.Min(1, r.uniformity / a.minUniformity)
                        - (r.ugrOk ? 0 : 0.1) - 0.0001 * a.fixtures.Count;
                    if (score > bestScore) { bestScore = score; best = r; bestFixtures = new List<Fixture>(a.fixtures); }
                    if (r.average < 0.9 * a.targetLux) break;
                }
                if (r != null && r.average > 2 * a.targetLux) break;
            }
            if (best == null) throw new ArgumentException("Светильник слишком слабый для этой площади");
            a.fixtures.Clear();
            a.fixtures.AddRange(bestFixtures);
            var result = scene.Calculate();
            result.warnings.Add("Автоподбор не выполнил все требования. Попробуйте другой светильник или высоту.");
            return result;
        }

        static double Position(int i, int n, double length, double inset)
        {
            if (n == 1) return length / 2;
            double step = length / (n - 1 + 2 * inset);
            return (inset + i) * step;
        }

        static double Skew(Area a, int[] n)
        {
            return Math.Abs(Math.Log((a.length / n[0]) / (a.width / n[1])));
        }

        public static List<V3> Mounts(Area a)
        {
            var list = new List<V3>();
            int perSide = Math.Max(2, a.masts / 2);
            for (int i = 0; i < perSide; i++)
            {
                // мачты вдоль длинных сторон
                double t = perSide == 2 ? 0.15 + 0.7 * i : (double)i / (perSide - 1);
                list.Add(new V3(a.length * t, -a.mastOffset, a.mountHeight));
                list.Add(new V3(a.length * t, a.width + a.mastOffset, a.mountHeight));
            }
            return list;
        }

        /// <summary>
        /// Нацеливание прожекторов: для заданного количества распределяем их так, чтобы минимизировать
        /// отклонение от целевой освещённости (тёмные точки штрафуются сильнее), затем увеличиваем количество.
        /// </summary>
        static Result Aimed(Scene scene, Luminaire lum)
        {
            var a = scene.area;
            a.fixtures.Clear();
            var grid = Scene.Grid(a);
            var points = new List<V3>();
            for (int i = 0; i < grid.nx; i++)
                for (int j = 0; j < grid.ny; j++)
                {
                    var point = new V3((i + 0.5) * grid.dx, (j + 0.5) * grid.dy, a.workPlane);
                    if (Scene.IsCalculationPoint(a, point)) points.Add(point);
                }

            var candidates = new List<Fixture>();
            foreach (var m in Mounts(a))
                for (int i = 0; i <= 14; i++)
                    for (int j = 0; j <= 8; j++)
                    {
                        var aim = new V3(i * a.length / 14, j * a.width / 8, 0);
                        double tilt = Math.Acos(-(aim - m).Normalized.z) * 180 / Math.PI;
                        if (tilt <= 70 && Geometry.Inside(Geometry.Outline(a), aim.x * 0.998 + a.length * 0.001, aim.y * 0.998 + a.width * 0.001)) candidates.Add(new Fixture { position = m, aim = aim, luminaire = lum.name }); // ограничиваем слепящий наклон
                    }
            if (candidates.Count == 0) throw new ArgumentException("Мачты слишком низкие: увеличьте высоту");

            var up = new V3(0, 0, 1);
            int np = points.Count;
            var contrib = new double[candidates.Count][];
            for (int c = 0; c < candidates.Count; c++)
            {
                contrib[c] = new double[np];
                for (int p = 0; p < np; p++)
                    contrib[c][p] = scene.Direct(candidates[c], lum, points[p], up) * a.maintenance;
            }

            double goal = a.targetLux * 1.12;
            var e = new double[np];
            var chosen = new List<int>();
            int estimate = (int)(a.targetLux * Geometry.PlanArea(a) / (lum.flux * a.maintenance));
            int count = Math.Max(2, Math.Min(MaxFixtures, estimate));
            List<int> best = null;
            double bestScore = double.MinValue;
            while (count <= MaxFixtures)
            {
                while (chosen.Count < count) Add(chosen, e, contrib, Pick(e, contrib, goal));
                for (int sweep = 0; sweep < 8; sweep++)
                {
                    bool moved = false;
                    for (int k = 0; k < chosen.Count; k++)
                    {
                        int old = chosen[k];
                        for (int p = 0; p < np; p++) e[p] -= contrib[old][p];
                        int next = Pick(e, contrib, goal);
                        chosen[k] = next;
                        for (int p = 0; p < np; p++) e[p] += contrib[next][p];
                        moved |= next != old;
                    }
                    if (!moved) break;
                }
                double sum = 0, min = double.MaxValue;
                for (int p = 0; p < np; p++) { sum += e[p]; min = Math.Min(min, e[p]); }
                double avg = sum / np, u = min / avg;
                double score = Math.Min(1, avg / a.targetLux) * 10 + Math.Min(a.minUniformity, u);
                if (score > bestScore) { bestScore = score; best = new List<int>(chosen); }
                if (avg >= a.targetLux && u >= a.minUniformity) break;
                if (avg > 2 * a.targetLux) break;
                count += Math.Max(1, count / 12);
            }
            foreach (var c in best) a.fixtures.Add(Clone(candidates[c]));
            var result = scene.Calculate();
            if (!result.luxOk || !result.uniformityOk)
                result.warnings.Add("Автоподбор не выполнил все требования. Измените высоту, число мачт или тип прожектора.");
            return result;
        }

        static void Add(List<int> chosen, double[] e, double[][] contrib, int c)
        {
            chosen.Add(c);
            for (int p = 0; p < e.Length; p++) e[p] += contrib[c][p];
        }

        static int Pick(double[] e, double[][] contrib, double goal)
        {
            int best = 0;
            double bestCost = double.MaxValue;
            for (int c = 0; c < contrib.Length; c++)
            {
                double cost = 0;
                var row = contrib[c];
                for (int p = 0; p < e.Length; p++)
                {
                    double d = (e[p] + row[p]) / goal - 1;
                    cost += d < 0 ? 4 * d * d : d * d;
                    if (cost >= bestCost) break;
                }
                if (cost < bestCost) { bestCost = cost; best = c; }
            }
            return best;
        }

        static Fixture Clone(Fixture f)
        {
            return new Fixture { position = f.position, aim = f.aim, rotation = f.rotation, luminaire = f.luminaire };
        }
    }
}
