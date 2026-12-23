using System;
using System.Collections.Generic;

namespace LightCalc
{
    public class Patch
    {
        public V3 center, normal;
        public double area, rho;
        public double direct, total; // лк
    }

    public class SurfaceResult
    {
        public string name;
        public double average, min, max; // лк
    }

    public class Result
    {
        public List<SurfaceResult> objects = new List<SurfaceResult>();
        public int nx, ny;
        public double x0, y0, dx, dy; // центры точек: x0 + (i+0.5)*dx
        public double[] lux;          // по строкам: [j*nx+i]
        public double average, min, max, uniformity;
        public double ugr;            // 0 - не рассчитывался
        public double watts, flux, wattsPerM2;
        public bool luxOk, uniformityOk, ugrOk;
        public List<string> warnings = new List<string>();
        public bool Ok { get { return luxOk && uniformityOk && ugrOk; } }
    }

    /// <summary>
    /// Точечный метод (прямой свет) + метод излучательности (отражения в прямоугольном помещении).
    /// Все освещённости - эксплуатационные (с учётом коэффициента эксплуатации).
    /// </summary>
    public class Scene
    {
        public readonly Area area;
        readonly Dictionary<string, Luminaire> library;
        public readonly List<Patch> patches = new List<Patch>();
        double[][] form; // form[i][j] - доля света площадки i, приходящая от j
        double[] radiosity;
        readonly List<V3> concave; // контур, если стены могут заслонять свет

        public Scene(Area area, IEnumerable<Luminaire> luminaires)
        {
            this.area = area;
            library = new Dictionary<string, Luminaire>();
            foreach (var l in luminaires) library[l.name] = l;
            if (area.length <= 0 || area.width <= 0 || area.height <= 0) throw new ArgumentException("Размеры должны быть больше нуля");
            if (area.kind == AreaKind.Room)
            {
                var outline = Geometry.Outline(area);
                if (!Geometry.IsConvex(outline)) concave = outline;
                BuildPatches();
            }
        }

        public Luminaire Find(string name)
        {
            Luminaire l;
            if (name != null && library.TryGetValue(name, out l)) return l;
            throw new ArgumentException("Не найден светильник: " + name);
        }

        void BuildPatches()
        {
            var outline = Geometry.Outline(area);
            double L = area.length, W = area.width, H = area.height;
            double size = Math.Sqrt(2 * (L * W + L * H + W * H) / 450.0);

            // пол и потолок: ячейки внутри контура
            int nx = Math.Max(2, (int)Math.Ceiling(L / size)), ny = Math.Max(2, (int)Math.Ceiling(W / size));
            if (area.roof == Roof.Gable && ny % 2 == 1) ny++; // граница ячеек по коньку
            var cells = new List<V3>();
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    var p = new V3((i + 0.5) * L / nx, (j + 0.5) * W / ny, 0);
                    if (Geometry.Inside(outline, p.x, p.y)) cells.Add(p);
                }
            if (cells.Count == 0) throw new ArgumentException("Не удалось разбить контур помещения");
            double cell = Geometry.PlanArea(area) / cells.Count;
            foreach (var p in cells)
            {
                AddPatch(p, new V3(0, 0, 1), cell, area.rhoFloor);
                var n = Geometry.CeilingNormal(area, p.y);
                AddPatch(new V3(p.x, p.y, Geometry.CeilingAt(area, p.x, p.y)), n, cell / -n.z, area.rhoCeiling);
            }

            double orientation = Math.Sign(Geometry.SignedArea(outline));
            for (int k = 0; k < outline.Count; k++)
            {
                V3 a = outline[k], edge = outline[(k + 1) % outline.Count] - a;
                double len = edge.Length;
                if (len < 1e-6) continue;
                var normal = new V3(-edge.y, edge.x, 0) * (orientation / len);
                int nu = Math.Max(area.roof == Roof.Flat ? 1 : 4, (int)Math.Ceiling(len / size));
                for (int i = 0; i < nu; i++)
                {
                    var p = a + edge * ((i + 0.5) / nu);
                    double h = Geometry.CeilingAt(area, p.x, p.y);
                    int nv = Math.Max(2, (int)Math.Ceiling(h / size));
                    for (int j = 0; j < nv; j++)
                        AddPatch(new V3(p.x, p.y, (j + 0.5) * h / nv), normal, len / nu * h / nv, area.rhoWalls);
                }
            }

            int count = patches.Count;
            form = new double[count][];
            for (int i = 0; i < count; i++) form[i] = Factors(patches[i].center, patches[i].normal);
        }

        void AddPatch(V3 center, V3 normal, double size, double rho)
        {
            patches.Add(new Patch { center = center, normal = normal, area = size, rho = Math.Max(0, Math.Min(0.95, rho)) });
        }

        /// <summary>Форм-факторы от точки ко всем площадкам. В замкнутом объёме их сумма равна 1.</summary>
        double[] Factors(V3 p, V3 normal)
        {
            var f = new double[patches.Count];
            double sum = 0;
            for (int j = 0; j < f.Length; j++)
            {
                var q = patches[j];
                var d = q.center - p;
                double r2 = d.Dot(d);
                if (r2 < 1e-9) continue;
                double r = Math.Sqrt(r2);
                double a = normal.Dot(d) / r, b = -q.normal.Dot(d) / r;
                if (a <= 1e-9 || b <= 1e-9) continue;
                if (concave != null && Geometry.CrossesWall(concave, p + normal * 0.002, q.center + q.normal * 0.002)) continue;
                f[j] = a * b * q.area / (Math.PI * r2 + q.area);
                sum += f[j];
            }
            if (sum > 0) for (int j = 0; j < f.Length; j++) f[j] /= sum;
            return f;
        }

        /// <summary>Прямая освещённость в точке от одного светильника (без коэффициента эксплуатации).</summary>
        public double Direct(Fixture f, Luminaire lum, V3 point, V3 normal)
        {
            var d = point - f.position;
            double r2 = d.Dot(d);
            if (r2 < 1e-6) return 0;
            var dir = d * (1 / Math.Sqrt(r2));
            double cosI = -normal.Dot(dir);
            if (cosI <= 0) return 0;
            double c, g;
            Angles(f, dir, out c, out g);
            double i = lum.Intensity(c, g);
            if (i <= 0) return 0;
            if (Shadowed(f.position, point)) return 0;
            return i * cosI / r2;
        }

        /// <summary>Углы C и gamma направления dir в системе координат светильника.</summary>
        public static void Angles(Fixture f, V3 dir, out double c, out double gamma)
        {
            var axis = (f.aim - f.position).Normalized;
            // C0: для светильника вниз - вдоль X помещения; для прожектора - горизонтально поперёк луча
            V3 c0;
            var side = axis.Cross(new V3(0, 0, 1));
            if (side.Length < 1e-6) c0 = new V3(1, 0, 0);
            else
            {
                double k = Math.Min(1, side.Length / 0.17); // плавный переход около вертикали
                c0 = k >= 1 ? side.Normalized : new V3(1, 0, 0);
                c0 = (c0 - axis * c0.Dot(axis)).Normalized;
            }
            // правая тройка при взгляде вниз: C90 = +Y помещения
            var c90 = c0.Cross(axis).Normalized;
            double rot = f.rotation * Math.PI / 180;
            var u = c0 * Math.Cos(rot) + c90 * Math.Sin(rot);
            var v = c90 * Math.Cos(rot) - c0 * Math.Sin(rot);
            gamma = Math.Acos(Math.Max(-1, Math.Min(1, axis.Dot(dir)))) * 180 / Math.PI;
            c = Math.Atan2(dir.Dot(v), dir.Dot(u)) * 180 / Math.PI;
        }

        bool Shadowed(V3 a, V3 b)
        {
            if (concave != null && Geometry.CrossesWall(concave, a, b)) return true;
            foreach (var o in area.obstacles)
            {
                double t0 = 1e-6, t1 = 1 - 1e-6;
                var d = b - a;
                if (Slab(a.x, d.x, o.min.x, o.max.x, ref t0, ref t1) && Slab(a.y, d.y, o.min.y, o.max.y, ref t0, ref t1)
                    && Slab(a.z, d.z, o.min.z, o.max.z, ref t0, ref t1)) return true;
            }
            return false;
        }

        static bool Slab(double p, double d, double lo, double hi, ref double t0, ref double t1)
        {
            if (Math.Abs(d) < 1e-12) return p > lo && p < hi;
            double a = (lo - p) / d, b = (hi - p) / d;
            if (a > b) { var t = a; a = b; b = t; }
            t0 = Math.Max(t0, a); t1 = Math.Min(t1, b);
            return t0 < t1;
        }

        double DirectAll(V3 p, V3 normal)
        {
            double e = 0;
            foreach (var f in area.fixtures) e += Direct(f, Find(f.luminaire), p, normal);
            return e * area.maintenance;
        }

        /// <summary>Решает баланс отражений. Вызывать после изменения светильников.</summary>
        public void Solve()
        {
            int n = patches.Count;
            radiosity = new double[n];
            foreach (var p in patches)
            {
                p.direct = DirectAll(p.center, p.normal);
                p.total = p.direct;
            }
            if (n == 0) return;
            for (int i = 0; i < n; i++) radiosity[i] = patches[i].rho * patches[i].direct;
            for (int it = 0; it < 200; it++)
            {
                double change = 0;
                for (int i = 0; i < n; i++)
                {
                    double s = 0;
                    var row = form[i];
                    for (int j = 0; j < n; j++) s += row[j] * radiosity[j];
                    patches[i].total = patches[i].direct + s;
                    double b = patches[i].rho * patches[i].total;
                    change = Math.Max(change, Math.Abs(b - radiosity[i]));
                    radiosity[i] = b;
                }
                if (change < 0.01) break;
            }
        }

        public double Indirect(V3 point, V3 normal)
        {
            if (patches.Count == 0) return 0;
            if (radiosity == null) Solve();
            var f = Factors(point, normal);
            double s = 0;
            for (int j = 0; j < f.Length; j++) s += f[j] * radiosity[j];
            return s;
        }

        public double Illuminance(V3 point, V3 normal)
        {
            return DirectAll(point, normal) + Indirect(point, normal);
        }

        public static bool IsCalculationPoint(Area a, V3 p)
        {
            if (!Geometry.Inside(Geometry.Outline(a), p.x, p.y)) return false;
            foreach (var o in a.obstacles)
                if (p.x > o.min.x && p.x < o.max.x && p.y > o.min.y && p.y < o.max.y && p.z >= o.min.z && p.z <= o.max.z) return false;
            return true;
        }

        /// <summary>Освещённость верха и боковых граней объекта (стол, стеллаж, фасад здания).</summary>
        void Measure(Obstacle o, Result r)
        {
            var d = o.max - o.min;
            if (d.x <= 0 || d.y <= 0 || d.z <= 0) return;
            V3 x = new V3(d.x, 0, 0), y = new V3(0, d.y, 0), z = new V3(0, 0, d.z);
            Face(r, o.name + ": верх", o.min + z, x, y, new V3(0, 0, 1));
            Face(r, o.name + ": сторона Y-", o.min, x, z, new V3(0, -1, 0));
            Face(r, o.name + ": сторона Y+", o.min + y, x, z, new V3(0, 1, 0));
            Face(r, o.name + ": сторона X-", o.min, y, z, new V3(-1, 0, 0));
            Face(r, o.name + ": сторона X+", o.min + x, y, z, new V3(1, 0, 0));
        }

        void Face(Result r, string name, V3 origin, V3 u, V3 v, V3 normal)
        {
            // грань вплотную к стене или вне помещения не измеряется
            var probe = origin + u * 0.5 + v * 0.5 + normal * 0.02;
            if (area.kind == AreaKind.Room && (!Geometry.Inside(Geometry.Outline(area), probe.x, probe.y)
                || probe.z > Geometry.CeilingAt(area, probe.x, probe.y))) return;
            int nu = Math.Max(3, Math.Min(10, (int)Math.Ceiling(u.Length))), nv = Math.Max(3, Math.Min(10, (int)Math.Ceiling(v.Length)));
            var s = new SurfaceResult { name = name, min = double.MaxValue };
            for (int i = 0; i < nu; i++)
                for (int j = 0; j < nv; j++)
                {
                    double e = Illuminance(origin + u * ((i + 0.5) / nu) + v * ((j + 0.5) / nv) + normal * 0.005, normal);
                    s.average += e / (nu * nv);
                    s.min = Math.Min(s.min, e);
                    s.max = Math.Max(s.max, e);
                }
            r.objects.Add(s);
        }

        /// <summary>Расчётная сетка по формуле EN 12464-1: p = 0.2 * 5^log10(d).</summary>
        public static Result Grid(Area a)
        {
            var r = new Result();
            double margin = a.layout == Layout.CeilingGrid ? Math.Min(0.5, 0.15 * Math.Min(a.length, a.width)) : 0;
            double l = a.length - 2 * margin, w = a.width - 2 * margin;
            double d = Math.Max(l, w);
            if (Math.Min(l, w) > 0 && d / Math.Min(l, w) >= 2) d = Math.Min(l, w);
            double p = Math.Min(10, 0.2 * Math.Pow(5, Math.Log10(d)));
            r.nx = Math.Max(3, Math.Min(60, (int)Math.Ceiling(l / p)));
            r.ny = Math.Max(3, Math.Min(60, (int)Math.Ceiling(w / p)));
            r.x0 = margin; r.y0 = margin;
            r.dx = l / r.nx; r.dy = w / r.ny;
            r.lux = new double[r.nx * r.ny];
            return r;
        }

        public Result Calculate()
        {
            Solve();
            var r = Grid(area);
            var up = new V3(0, 0, 1);
            double sum = 0;
            r.min = double.MaxValue;
            int count = 0;
            for (int j = 0; j < r.ny; j++)
                for (int i = 0; i < r.nx; i++)
                {
                    var p = new V3(r.x0 + (i + 0.5) * r.dx, r.y0 + (j + 0.5) * r.dy, area.workPlane);
                    if (!IsCalculationPoint(area, p)) { r.lux[j * r.nx + i] = double.NaN; continue; }
                    double e = Illuminance(p, up);
                    count++;
                    r.lux[j * r.nx + i] = e;
                    sum += e;
                    r.min = Math.Min(r.min, e);
                    r.max = Math.Max(r.max, e);
                }
            if (count == 0) throw new ArgumentException("Нет расчётных точек: объекты закрывают всю расчётную плоскость или контур слишком мал");
            r.average = sum / count;
            foreach (var o in area.obstacles) Measure(o, r);
            r.uniformity = r.average > 0 ? r.min / r.average : 0;
            foreach (var f in area.fixtures)
            {
                var l = Find(f.luminaire);
                r.watts += l.watts;
                r.flux += l.flux;
                if ((f.position - new V3(f.position.x, f.position.y, area.workPlane)).Length < 5 * Math.Max(l.areaWidth, l.areaLength)
                    && r.warnings.Count == 0)
                    r.warnings.Add("Светильник близко к расчётной плоскости: точечный метод даёт повышенную погрешность.");
            }
            r.wattsPerM2 = r.watts / Geometry.PlanArea(area);
            if (area.maxUgr > 0 && area.kind == AreaKind.Room && area.fixtures.Count > 0) r.ugr = Ugr();
            r.luxOk = r.average >= area.targetLux;
            r.uniformityOk = r.uniformity >= area.minUniformity;
            r.ugrOk = area.maxUgr <= 0 || r.ugr <= area.maxUgr + 0.05;
            return r;
        }

        /// <summary>
        /// Оценка UGR (CIE 117) для наблюдателей у середины стен, глаза на 1,2 м.
        /// Возвращает худшее значение.
        /// </summary>
        public double Ugr()
        {
            double eye = Math.Min(1.2, area.height * 0.8), L = area.length, W = area.width;
            double worst = 0;
            var observers = new[]
            {
                new[] { new V3(0.1, W / 2, eye), new V3(1, 0, 0) },
                new[] { new V3(L - 0.1, W / 2, eye), new V3(-1, 0, 0) },
                new[] { new V3(L / 2, 0.1, eye), new V3(0, 1, 0) },
                new[] { new V3(L / 2, W - 0.1, eye), new V3(0, -1, 0) },
            };
            var up = new V3(0, 0, 1);
            foreach (var o in observers)
            {
                V3 pos = o[0], view = o[1];
                if (!Geometry.Inside(Geometry.Outline(area), pos.x, pos.y)) continue;
                var side = view.Cross(up);
                double lb = Indirect(pos, view) / Math.PI;
                if (lb <= 0) continue;
                double sum = 0;
                foreach (var f in area.fixtures)
                {
                    var lum = Find(f.luminaire);
                    var d = f.position - pos;
                    double r = d.Length;
                    var dir = d * (1 / r);
                    double fwd = dir.Dot(view);
                    if (concave != null && Geometry.CrossesWall(concave, pos, f.position)) continue;
                    if (fwd <= 0 || d.z <= 0) continue; // только источники впереди и выше глаз
                    double c, g;
                    Angles(f, dir * -1, out c, out g);
                    double i = lum.Intensity(c, g);
                    double cosG = Math.Cos(g * Math.PI / 180);
                    double projected = lum.areaWidth * lum.areaLength * cosG;
                    if (i <= 0 || projected <= 1e-6 || Shadowed(f.position, pos)) continue;
                    double luminance = i / projected;
                    double omega = projected / (r * r);
                    double p = Guth(Math.Atan2(Math.Abs(dir.Dot(side)), dir.z) * 180 / Math.PI,
                                    Math.Acos(Math.Min(1, fwd)) * 180 / Math.PI);
                    sum += luminance * luminance * omega / (p * p);
                }
                if (sum > 0) worst = Math.Max(worst, 8 * Math.Log10(0.25 / lb * sum));
            }
            return Math.Max(0, worst);
        }

        /// <summary>Индекс позиции Гута; tau и sigma в градусах.</summary>
        public static double Guth(double tau, double sigma)
        {
            double a = (35.2 - 0.31889 * tau - 1.22 * Math.Exp(-2 * tau / 9)) * 1e-3 * sigma;
            double b = (21 + 0.26667 * tau - 0.002963 * tau * tau) * 1e-5 * sigma * sigma;
            return Math.Exp(a + b);
        }
    }
}
