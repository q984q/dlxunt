using System;
using System.Collections.Generic;
using System.Globalization;

namespace LightCalc
{
    public class Drawing
    {
        public List<V3> lines = new List<V3>();           // пары точек, метры
        public List<List<V3>> contours = new List<List<V3>>(); // замкнутые полилинии, по убыванию площади
    }

    /// <summary>Чтение текстового DXF: LINE, LWPOLYLINE, POLYLINE. Блоки, дуги и DWG не читаются.</summary>
    public static class Dxf
    {
        public static Drawing Parse(string text)
        {
            var s = text.Replace("\r", "").Split('\n');
            var pairs = new List<KeyValuePair<int, string>>();
            for (int i = 0; i + 1 < s.Length; i += 2)
            {
                int code;
                if (!int.TryParse(s[i].Trim(), out code)) throw new FormatException("Это не текстовый DXF. Сохраните чертёж как ASCII DXF.");
                pairs.Add(new KeyValuePair<int, string>(code, s[i + 1].Trim()));
            }

            var drawing = new Drawing();
            int units = 0;
            string section = "", entity = "";
            var points = new List<V3>();
            var line = new double[4];
            bool closed = false, polyline = false;
            double x = 0;

            Action flush = () =>
            {
                if (entity == "LINE") { drawing.lines.Add(new V3(line[0], line[1], 0)); drawing.lines.Add(new V3(line[2], line[3], 0)); }
                if (entity == "LWPOLYLINE") AddPolyline(drawing, points, closed);
            };

            for (int i = 0; i < pairs.Count; i++)
            {
                int code = pairs[i].Key;
                string v = pairs[i].Value;
                if (code == 9 && v == "$INSUNITS" && i + 1 < pairs.Count) { int.TryParse(pairs[i + 1].Value, out units); continue; }
                if (code == 2 && entity == "SECTION") { section = v; continue; }
                if (code == 0)
                {
                    if (section == "ENTITIES") flush();
                    if (v == "SEQEND" && polyline) { AddPolyline(drawing, points, closed); polyline = false; }
                    entity = v;
                    if (v == "LWPOLYLINE" || v == "POLYLINE") { points = new List<V3>(); closed = false; }
                    if (v == "POLYLINE") polyline = true;
                    if (v == "LINE") line = new double[4];
                    if (v == "ENDSEC") section = "";
                    continue;
                }
                if (section != "ENTITIES") continue;
                double d;
                bool isNumber = double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
                if (!isNumber) continue;
                if (entity == "LINE")
                {
                    if (code == 10) line[0] = d; else if (code == 20) line[1] = d; else if (code == 11) line[2] = d; else if (code == 21) line[3] = d;
                }
                else if (entity == "LWPOLYLINE" || entity == "VERTEX")
                {
                    if (code == 10) x = d;
                    else if (code == 20) points.Add(new V3(x, d, 0));
                }
                if (code == 70 && (entity == "LWPOLYLINE" || entity == "POLYLINE")) closed = ((int)d & 1) != 0;
            }
            if (drawing.lines.Count == 0) throw new FormatException("В DXF не найдено линий (блоки нужно предварительно расчленить)");
            Scale(drawing, units);
            drawing.contours.Sort((a, b) => Math.Abs(Geometry.SignedArea(b)).CompareTo(Math.Abs(Geometry.SignedArea(a))));
            return drawing;
        }

        static void AddPolyline(Drawing d, List<V3> p, bool closed)
        {
            if (p.Count < 2) return;
            bool repeated = p.Count > 3 && (p[0] - p[p.Count - 1]).Length < 1e-6;
            if (repeated) { p.RemoveAt(p.Count - 1); closed = true; }
            for (int i = 0; i < p.Count - (closed ? 0 : 1); i++) { d.lines.Add(p[i]); d.lines.Add(p[(i + 1) % p.Count]); }
            if (closed && p.Count >= 3) d.contours.Add(new List<V3>(p));
        }

        /// <summary>Переводит в метры и сдвигает чертёж в начало координат.</summary>
        static void Scale(Drawing d, int units)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            foreach (var p in d.lines) { x0 = Math.Min(x0, p.x); y0 = Math.Min(y0, p.y); x1 = Math.Max(x1, p.x); y1 = Math.Max(y1, p.y); }
            double k = units == 1 ? 0.0254 : units == 2 ? 0.3048 : units == 4 ? 0.001 : units == 5 ? 0.01 : units == 6 ? 1
                : Math.Max(x1 - x0, y1 - y0) > 500 ? 0.001 : 1; // единицы не указаны: большие числа считаем миллиметрами
            Func<V3, V3> map = p => new V3((p.x - x0) * k, (p.y - y0) * k, 0);
            for (int i = 0; i < d.lines.Count; i++) d.lines[i] = map(d.lines[i]);
            foreach (var c in d.contours)
                for (int i = 0; i < c.Count; i++) c[i] = map(c[i]);
        }
    }
}
