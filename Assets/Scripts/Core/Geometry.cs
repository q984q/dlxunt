using System;
using System.Collections.Generic;

namespace LightCalc
{
    /// <summary>Контур помещения в плане и форма крыши.</summary>
    public static class Geometry
    {
        public static List<V3> Outline(Area a)
        {
            if (a.outline != null && a.outline.Count >= 3) return a.outline;
            return new List<V3> { new V3(0, 0, 0), new V3(a.length, 0, 0), new V3(a.length, a.width, 0), new V3(0, a.width, 0) };
        }

        public static double SignedArea(List<V3> p)
        {
            double s = 0;
            for (int i = 0; i < p.Count; i++)
            {
                V3 a = p[i], b = p[(i + 1) % p.Count];
                s += a.x * b.y - b.x * a.y;
            }
            return s / 2;
        }

        public static double PlanArea(Area a) { return Math.Abs(SignedArea(Outline(a))); }

        public static bool Inside(List<V3> p, double x, double y)
        {
            bool inside = false;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                if ((p[i].y > y) != (p[j].y > y) && x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x)
                    inside = !inside;
            return inside;
        }

        public static bool IsConvex(List<V3> p)
        {
            int sign = 0;
            for (int i = 0; i < p.Count; i++)
            {
                V3 a = p[i], b = p[(i + 1) % p.Count], c = p[(i + 2) % p.Count];
                double z = (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x);
                if (Math.Abs(z) < 1e-9) continue;
                if (sign != 0 && Math.Sign(z) != sign) return false;
                sign = Math.Sign(z);
            }
            return true;
        }

        /// <summary>Пересекает ли отрезок в плане какую-либо стену (не считая концов).</summary>
        public static bool CrossesWall(List<V3> p, V3 a, V3 b)
        {
            double rx = b.x - a.x, ry = b.y - a.y;
            for (int i = 0; i < p.Count; i++)
            {
                V3 c = p[i], d = p[(i + 1) % p.Count];
                double sx = d.x - c.x, sy = d.y - c.y;
                double den = rx * sy - ry * sx;
                if (Math.Abs(den) < 1e-12) continue;
                double t = ((c.x - a.x) * sy - (c.y - a.y) * sx) / den;
                double u = ((c.x - a.x) * ry - (c.y - a.y) * rx) / den;
                if (t > 1e-4 && t < 1 - 1e-4 && u >= 0 && u <= 1) return true;
            }
            return false;
        }

        /// <summary>Высота потолка в точке. Конёк двускатной крыши идёт вдоль X.</summary>
        public static double CeilingAt(Area a, double x, double y)
        {
            if (a.roof == Roof.Flat || a.width <= 0) return a.height;
            double t = Math.Max(0, Math.Min(1, y / a.width));
            if (a.roof == Roof.Gable) t = 1 - Math.Abs(2 * t - 1);
            return a.height + (a.ridgeHeight - a.height) * t;
        }

        /// <summary>Нормаль потолка, направленная внутрь помещения.</summary>
        public static V3 CeilingNormal(Area a, double y)
        {
            if (a.roof == Roof.Flat) return new V3(0, 0, -1);
            double run = a.roof == Roof.Gable ? a.width / 2 : a.width;
            double slope = (a.ridgeHeight - a.height) / run;
            if (a.roof == Roof.Gable && y > a.width / 2) slope = -slope;
            return new V3(0, slope, -1).Normalized;
        }

        /// <summary>
        /// Разбивает контур на треугольники со стороной не больше step (для 3D-вида).
        /// splitY - линия конька, по ней треугольники разрезаются (NaN - не резать).
        /// </summary>
        public static List<V3[]> Triangles(List<V3> outline, double step, double splitY)
        {
            var result = new List<V3[]>();
            var index = new List<int>();
            for (int i = 0; i < outline.Count; i++) index.Add(i);
            double orientation = Math.Sign(SignedArea(outline));
            while (index.Count >= 3)
            {
                int ear = -1;
                for (int k = 0; k < index.Count && ear < 0; k++)
                {
                    V3 a = outline[index[(k + index.Count - 1) % index.Count]], b = outline[index[k]], c = outline[index[(k + 1) % index.Count]];
                    if (Cross(a, b, c) * orientation <= 1e-12) continue;
                    bool empty = true;
                    foreach (var other in index)
                    {
                        var p = outline[other];
                        if ((p - a).Length < 1e-9 || (p - b).Length < 1e-9 || (p - c).Length < 1e-9) continue;
                        if (Cross(a, b, p) * orientation >= 0 && Cross(b, c, p) * orientation >= 0 && Cross(c, a, p) * orientation >= 0) { empty = false; break; }
                    }
                    if (empty) ear = k;
                }
                if (ear < 0) ear = 0; // вырожденный контур: отрезаем любую вершину, чтобы завершиться
                var t = new[] { outline[index[(ear + index.Count - 1) % index.Count]], outline[index[ear]], outline[index[(ear + 1) % index.Count]] };
                if (Math.Abs(Cross(t[0], t[1], t[2])) > 1e-9)
                    foreach (var part in Split(t, splitY)) Subdivide(part, step, result, 0);
                index.RemoveAt(ear);
            }
            return result;
        }

        static double Cross(V3 a, V3 b, V3 c) { return (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x); }

        static IEnumerable<V3[]> Split(V3[] t, double y)
        {
            if (double.IsNaN(y)) { yield return t; yield break; }
            foreach (double side in new[] { -1.0, 1.0 })
            {
                var poly = new List<V3>();
                for (int i = 0; i < 3; i++)
                {
                    V3 a = t[i], b = t[(i + 1) % 3];
                    double da = (a.y - y) * side, db = (b.y - y) * side;
                    if (da >= 0) poly.Add(a);
                    if (da * db < 0) poly.Add(a + (b - a) * (da / (da - db)));
                }
                for (int i = 2; i < poly.Count; i++) yield return new[] { poly[0], poly[i - 1], poly[i] };
            }
        }

        static void Subdivide(V3[] t, double step, List<V3[]> output, int depth)
        {
            int longest = 0;
            double max = 0;
            for (int i = 0; i < 3; i++)
            {
                double len = (t[(i + 1) % 3] - t[i]).Length;
                if (len > max) { max = len; longest = i; }
            }
            if (max <= step || depth > 16) { output.Add(t); return; }
            V3 a = t[longest], b = t[(longest + 1) % 3], c = t[(longest + 2) % 3], m = (a + b) * 0.5;
            Subdivide(new[] { a, m, c }, step, output, depth + 1);
            Subdivide(new[] { m, b, c }, step, output, depth + 1);
        }

        /// <summary>Задаёт новый контур и переносит всё так, чтобы габарит начинался в (0, 0).</summary>
        public static void SetOutline(Area a, IList<V3> points)
        {
            if (points.Count < 3) throw new ArgumentException("Нужно минимум 3 точки контура");
            var list = new List<V3>(points);
            if (Math.Abs(SignedArea(list)) < 0.5) throw new ArgumentException("Контур слишком мал или пересекает сам себя");
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var p in list) { x0 = Math.Min(x0, p.x); y0 = Math.Min(y0, p.y); x1 = Math.Max(x1, p.x); y1 = Math.Max(y1, p.y); }
            var shift = new V3(-x0, -y0, 0);
            a.outline = new List<V3>();
            foreach (var p in list) a.outline.Add(new V3(p.x - x0, p.y - y0, 0));
            a.length = x1 - x0;
            a.width = y1 - y0;
            a.underlay.offset = a.underlay.offset + shift;
            for (int i = 0; i < a.underlay.lines.Count; i++) a.underlay.lines[i] = a.underlay.lines[i] + shift;
            foreach (var o in a.obstacles) { o.min = o.min + shift; o.max = o.max + shift; }
            a.fixtures.Clear();
        }
    }
}
