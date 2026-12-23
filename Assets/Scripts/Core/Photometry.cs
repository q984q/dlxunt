using System;
using System.Collections.Generic;
using System.Globalization;

namespace LightCalc
{
    /// <summary>
    /// Светильник с таблицей силы света (фотометрия типа C).
    /// cd[i][j] - сила света в канделах для плоскости cAngles[i] и угла gAngles[j] от оптической оси.
    /// </summary>
    public class Luminaire
    {
        public string name;
        public double flux;   // лм
        public double watts;
        public double areaWidth, areaLength; // светящая поверхность, м (для UGR)
        public double[] cAngles; // 0..360, возрастают; cAngles[0] == 0
        public double[] gAngles; // возрастают
        public double[][] cd;

        public double Intensity(double c, double g)
        {
            int last = gAngles.Length - 1;
            if (g > gAngles[last] + 1e-6 || g < gAngles[0] - 1e-6) return 0;
            int j = Lower(gAngles, g);
            int j2 = Math.Min(j + 1, last);
            double tg = j2 == j ? 0 : (g - gAngles[j]) / (gAngles[j2] - gAngles[j]);
            tg = Math.Max(0, Math.Min(1, tg));

            c %= 360; if (c < 0) c += 360;
            int n = cAngles.Length;
            int i = Lower(cAngles, c);
            int i2 = (i + 1) % n;
            double c2 = i2 == 0 ? 360 : cAngles[i2];
            double tc = n == 1 ? 0 : (c - cAngles[i]) / (c2 - cAngles[i]);

            double a = cd[i][j] + (cd[i][j2] - cd[i][j]) * tg;
            double b = cd[i2][j] + (cd[i2][j2] - cd[i2][j]) * tg;
            return a + (b - a) * tc;
        }

        static int Lower(double[] a, double v)
        {
            int lo = 0, hi = a.Length - 1;
            while (lo < hi)
            {
                int m = (lo + hi + 1) / 2;
                if (a[m] <= v) lo = m; else hi = m - 1;
            }
            return lo;
        }

        /// <summary>Световой поток, полученный интегрированием таблицы.</summary>
        public double IntegratedFlux()
        {
            double sum = 0;
            const int nc = 72, ng = 360;
            double dc = 2 * Math.PI / nc, dg = Math.PI / ng;
            for (int i = 0; i < nc; i++)
                for (int j = 0; j < ng; j++)
                {
                    double g = (j + 0.5) * dg;
                    sum += Intensity((i + 0.5) * 360.0 / nc, g * 180 / Math.PI) * Math.Sin(g) * dc * dg;
                }
            return sum;
        }

        /// <summary>Модельная (не каталожная) кривая I = I0*cos^n. n=1 - ламбертовская, больше n - уже луч.</summary>
        public static Luminaire Cosine(string name, double flux, double watts, double n, double w, double l)
        {
            var g = new double[91];
            var row = new double[91];
            double i0 = flux * (n + 1) / (2 * Math.PI);
            for (int k = 0; k <= 90; k++)
            {
                g[k] = k;
                row[k] = i0 * Math.Pow(Math.Max(0, Math.Cos(k * Math.PI / 180)), n);
            }
            return new Luminaire
            {
                name = name, flux = flux, watts = watts, areaWidth = w, areaLength = l,
                cAngles = new[] { 0.0 }, gAngles = g, cd = new[] { row }
            };
        }

        public static List<Luminaire> Samples()
        {
            return new List<Luminaire>
            {
                Cosine("Тест: панель 600x600, 36 Вт", 4000, 36, 3, 0.6, 0.6),
                Cosine("Тест: даунлайт, 15 Вт", 1500, 15, 4, 0.15, 0.15),
                Cosine("Тест: колокол, 150 Вт", 22000, 150, 6, 0.35, 0.35),
                Cosine("Тест: прожектор 90°, 200 Вт", 28000, 200, 2, 0.4, 0.4),
                Cosine("Тест: прожектор 60°, 500 Вт", 70000, 500, 5, 0.5, 0.5),
                Cosine("Тест: прожектор 30°, 1200 Вт", 165000, 1200, 20, 0.6, 0.6),
            };
        }
    }

    public static class PhotometryParser
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static Luminaire Parse(string fileName, string text)
        {
            if (fileName.EndsWith(".ies", StringComparison.OrdinalIgnoreCase)) return ParseIes(fileName, text);
            if (fileName.EndsWith(".ldt", StringComparison.OrdinalIgnoreCase)) return ParseLdt(fileName, text);
            throw new FormatException("Нужен файл .ies или .ldt");
        }

        static double Num(string s)
        {
            return double.Parse(s.Trim().Replace(',', '.'), NumberStyles.Float, Inv);
        }

        /// <summary>IESNA LM-63, только фотометрия типа C.</summary>
        public static Luminaire ParseIes(string name, string text)
        {
            var lines = text.Replace("\r", "").Split('\n');
            int t = Array.FindIndex(lines, l => l.TrimStart().StartsWith("TILT", StringComparison.OrdinalIgnoreCase));
            if (t < 0) throw new FormatException("IES: нет строки TILT");
            var tilt = lines[t].Substring(lines[t].IndexOf('=') + 1).Trim().ToUpperInvariant();
            if (tilt != "NONE" && tilt != "INCLUDE") throw new FormatException("IES: внешний TILT-файл не поддерживается");

            var tok = string.Join(" ", lines, t + 1, lines.Length - t - 1)
                .Split(new[] { ' ', '\t', ',', '\u001a' }, StringSplitOptions.RemoveEmptyEntries);
            int p = 0;
            Func<double> next = () =>
            {
                if (p >= tok.Length) throw new FormatException("IES: файл обрезан");
                return Num(tok[p++]);
            };
            if (tilt == "INCLUDE")
            {
                next();
                int pairs = (int)next();
                p += pairs * 2;
            }

            next(); // число ламп
            double lumensPerLamp = next();
            double lamps = Num(tok[p - 2]);
            double mult = next();
            int nv = (int)next(), nh = (int)next();
            int type = (int)next();
            if (type != 1) throw new FormatException("IES: поддерживается только тип C");
            int units = (int)next();
            double w = next(), l = next(); next();
            double ballast = next(); next();
            double watts = next();
            double m = units == 1 ? 0.3048 : 1.0;

            var v = new double[nv];
            for (int i = 0; i < nv; i++) v[i] = next();
            var h = new double[nh];
            for (int i = 0; i < nh; i++) h[i] = next();
            var data = new double[nh][];
            for (int i = 0; i < nh; i++)
            {
                data[i] = new double[nv];
                for (int j = 0; j < nv; j++) data[i][j] = next() * mult * ballast;
            }

            // разворачиваем симметрию в полный круг 0..360
            var full = new SortedDictionary<double, double[]>();
            double lastH = h[nh - 1], firstH = h[0];
            for (int i = 0; i < nh; i++)
            {
                double c = h[i];
                if (nh == 1) full[0] = data[i];
                else if (lastH <= 90 && firstH >= 0) { Put(full, c, data[i]); Put(full, 180 - c, data[i]); Put(full, 180 + c, data[i]); Put(full, 360 - c, data[i]); }
                else if (firstH >= 90) { Put(full, c, data[i]); Put(full, 180 - c, data[i]); } // симметрия относительно плоскости 90-270
                else if (lastH <= 180) { Put(full, c, data[i]); Put(full, 360 - c, data[i]); }
                else Put(full, c, data[i]);
            }

            var lum = Build(name, full, v);
            // отрицательные размеры означают круглую/эллиптическую поверхность
            lum.areaWidth = Math.Abs(w) * m;
            lum.areaLength = Math.Abs(l) * m;
            lum.watts = watts;
            lum.flux = lumensPerLamp > 0 ? lumensPerLamp * lamps : lum.IntegratedFlux();
            return lum;
        }

        static void Put(SortedDictionary<double, double[]> d, double c, double[] row)
        {
            c %= 360; if (c < 0) c += 360;
            d[c] = row;
        }

        static Luminaire Build(string name, SortedDictionary<double, double[]> full, double[] g)
        {
            var c = new List<double>(full.Keys);
            var rows = new List<double[]>();
            foreach (var k in c) rows.Add(full[k]);
            if (c[0] > 1e-9) { c.Insert(0, 0); rows.Insert(0, rows[0]); }
            return new Luminaire { name = name, cAngles = c.ToArray(), gAngles = g, cd = rows.ToArray() };
        }

        /// <summary>EULUMDAT. Значения в файле заданы в кд на 1000 лм.</summary>
        public static Luminaire ParseLdt(string name, string text)
        {
            var s = text.Replace("\r", "").Split('\n');
            if (s.Length < 30) throw new FormatException("LDT: файл слишком короткий");
            int isym = (int)Num(s[2]);
            int mc = (int)Num(s[3]);
            int ng = (int)Num(s[5]);
            double len = Num(s[15]) / 1000, wid = Num(s[16]) / 1000;
            if (wid <= 0) wid = len; // круглый
            double conv = Num(s[23]); if (conv <= 0) conv = 1;
            int sets = (int)Num(s[25]);
            // блок ламп: 6 параметров по sets строк каждый
            int p = 26;
            double flux = Num(s[p + 2 * sets]); // поток первого набора ламп
            double watts = Num(s[p + 5 * sets]);
            int count = Math.Abs((int)Num(s[p]));
            p += 6 * sets;
            p += 10; // прямые отношения
            var c = new double[mc];
            for (int i = 0; i < mc; i++) c[i] = Num(s[p++]);
            var g = new double[ng];
            for (int i = 0; i < ng; i++) g[i] = Num(s[p++]);

            var planes = new List<int>();
            for (int i = 0; i < mc; i++)
            {
                double a = c[i];
                bool stored = isym == 0 || (isym == 1 && i == 0) || (isym == 2 && a <= 180)
                    || (isym == 3 && a >= 90 && a <= 270) || (isym == 4 && a <= 90);
                if (stored) planes.Add(i);
            }
            if (isym == 3) planes.Sort((a, b) => c[a].CompareTo(c[b]));

            // коэффициент "кд/клм": поток всех ламп набора (count - число ламп)
            double k = flux / 1000.0 * conv;
            if (count == 0) throw new FormatException("LDT: не указано число ламп");
            var full = new SortedDictionary<double, double[]>();
            foreach (var i in planes)
            {
                var row = new double[ng];
                for (int j = 0; j < ng; j++) row[j] = Num(s[p++]) * k;
                double a = c[i];
                Put(full, a, row);
                if (isym == 2 || isym == 4) Put(full, 360 - a, row);
                if (isym == 3) Put(full, 180 - a, row);
                if (isym == 4) { Put(full, 180 - a, row); Put(full, 180 + a, row); }
            }
            var lum = Build(name, full, g);
            lum.flux = flux;
            lum.watts = watts;
            lum.areaLength = len;
            lum.areaWidth = wid;
            return lum;
        }
    }
}
