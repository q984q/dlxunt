using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LightCalc
{
    public static class Report
    {
        static string N(double v, string format = "0")
        {
            return v.ToString(format, CultureInfo.InvariantCulture);
        }

        static string Esc(string s)
        {
            return (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>Цвет псевдоцветовой шкалы, t = 0..1.</summary>
        public static void Color(double t, out double r, out double g, out double b)
        {
            double[,] s = { { 0.05, 0.02, 0.25 }, { 0, 0.3, 0.9 }, { 0, 0.75, 0.6 }, { 0.3, 0.85, 0.1 }, { 1, 0.85, 0 }, { 1, 0.3, 0 }, { 0.8, 0, 0 } };
            t = Math.Max(0, Math.Min(1, t)) * 6;
            int i = Math.Min(5, (int)t);
            double k = t - i;
            r = s[i, 0] + (s[i + 1, 0] - s[i, 0]) * k;
            g = s[i, 1] + (s[i + 1, 1] - s[i, 1]) * k;
            b = s[i, 2] + (s[i + 1, 2] - s[i, 2]) * k;
        }

        public static string Html(Project project, IList<Luminaire> library)
        {
            var h = new StringBuilder();
            h.Append("<!doctype html><html lang=\"ru\"><head><meta charset=\"utf-8\"><title>").Append(Esc(project.name))
             .Append("</title><style>body{font:14px sans-serif;max-width:900px;margin:24px auto;padding:0 12px}table{border-collapse:collapse;margin:8px 0}td,th{border:1px solid #bbb;padding:3px 9px;text-align:left}.ok{color:#087a2f}.no{color:#c0170f}svg{max-width:100%;height:auto}section{page-break-before:always}</style></head><body>");
            h.Append("<h1>Светотехнический расчёт: ").Append(Esc(project.name)).Append("</h1>");
            if (!string.IsNullOrEmpty(project.client)) h.Append("<p>Заказчик: ").Append(Esc(project.client)).Append("</p>");
            h.Append("<p><b>Предварительный расчёт.</b> Помещения считаются пустыми прямоугольными объёмами с матовыми поверхностями; препятствия дают только тень. UGR - оценка. Нормы сверьте с действующими стандартами.</p>");

            foreach (var a in project.areas)
            {
                var r = new Scene(a, library).Calculate();
                h.Append("<section><h2>").Append(Esc(a.name)).Append("</h2><p>")
                 .Append(N(a.length, "0.##")).Append(" x ").Append(N(a.width, "0.##")).Append(" м, площадь ").Append(N(Geometry.PlanArea(a), "0.#"))
                 .Append(" м²").Append(a.roof == Roof.Flat ? "" : (a.roof == Roof.Shed ? ", односкатная крыша до " : ", двускатная крыша до ") + N(a.ridgeHeight, "0.##") + " м")
                 .Append(", высота подвеса ").Append(N(a.mountHeight, "0.##"))
                 .Append(" м, расчётная плоскость ").Append(N(a.workPlane, "0.##")).Append(" м, коэффициент эксплуатации ").Append(N(a.maintenance, "0.##"));
                if (a.kind == AreaKind.Room)
                    h.Append(", отражение потолок/стены/пол ").Append(N(a.rhoCeiling * 100)).Append('/').Append(N(a.rhoWalls * 100)).Append('/').Append(N(a.rhoFloor * 100)).Append(" %");
                h.Append("</p><table><tr><th>Показатель</th><th>Расчёт</th><th>Норма</th></tr>");
                Row(h, "Средняя освещённость Em, лк", N(r.average), "≥ " + N(a.targetLux), r.luxOk);
                Row(h, "Равномерность U0 = Emin/Em", N(r.uniformity, "0.00"), "≥ " + N(a.minUniformity, "0.00"), r.uniformityOk);
                if (a.maxUgr > 0 && a.kind == AreaKind.Room) Row(h, "UGR", N(r.ugr, "0.0"), "≤ " + N(a.maxUgr), r.ugrOk);
                h.Append("</table><p>Emin ").Append(N(r.min)).Append(" лк, Emax ").Append(N(r.max)).Append(" лк, мощность ")
                 .Append(N(r.watts)).Append(" Вт (").Append(N(r.wattsPerM2, "0.0")).Append(" Вт/м²), светильников: ").Append(a.fixtures.Count).Append("</p>");
                foreach (var w in r.warnings) h.Append("<p class=\"no\">").Append(Esc(w)).Append("</p>");
                Plan(h, a, r);
                if (r.objects.Count > 0)
                {
                    h.Append("<h3>Освещённость объектов</h3><table><tr><th>Поверхность</th><th>Em, лк</th><th>Emin</th><th>Emax</th></tr>");
                    foreach (var o in r.objects)
                        h.Append("<tr><td>").Append(Esc(o.name)).Append("</td><td>").Append(N(o.average)).Append("</td><td>").Append(N(o.min)).Append("</td><td>").Append(N(o.max)).Append("</td></tr>");
                    h.Append("</table>");
                }
                h.Append("<h3>Светильники</h3><table><tr><th>№</th><th>Тип</th><th>X, Y, Z (м)</th><th>Прицел X, Y (м)</th><th>Наклон</th></tr>");
                for (int i = 0; i < a.fixtures.Count; i++)
                {
                    var f = a.fixtures[i];
                    double tilt = Math.Acos(Math.Max(-1, Math.Min(1, -(f.aim - f.position).Normalized.z))) * 180 / Math.PI;
                    h.Append("<tr><td>").Append(i + 1).Append("</td><td>").Append(Esc(f.luminaire)).Append("</td><td>")
                     .Append(N(f.position.x, "0.00")).Append("; ").Append(N(f.position.y, "0.00")).Append("; ").Append(N(f.position.z, "0.00"))
                     .Append("</td><td>").Append(N(f.aim.x, "0.00")).Append("; ").Append(N(f.aim.y, "0.00")).Append("</td><td>").Append(N(tilt)).Append("°</td></tr>");
                }
                h.Append("</table></section>");
            }
            Specification(h, project, library);
            return h.Append("</body></html>").ToString();
        }

        static void Specification(StringBuilder h, Project project, IList<Luminaire> library)
        {
            var count = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var a in project.areas)
                foreach (var f in a.fixtures)
                {
                    int n;
                    count.TryGetValue(f.luminaire, out n);
                    count[f.luminaire] = n + 1;
                }
            h.Append("<section><h2>Спецификация оборудования</h2><table><tr><th>Светильник</th><th>Кол-во</th><th>Мощность, кВт</th><th>Цена, ₸</th><th>Сумма, ₸</th></tr>");
            double total = 0, watts = 0;
            bool missing = false;
            foreach (var pair in count)
            {
                double w = 0;
                foreach (var l in library) if (l.name == pair.Key) w = l.watts * pair.Value;
                double price = project.PriceOf(pair.Key);
                watts += w;
                total += price * pair.Value;
                missing |= price <= 0;
                h.Append("<tr><td>").Append(Esc(pair.Key)).Append("</td><td>").Append(pair.Value).Append("</td><td>").Append(N(w / 1000, "0.00"))
                 .Append("</td><td>").Append(price > 0 ? N(price) : "—").Append("</td><td>").Append(price > 0 ? N(price * pair.Value) : "—").Append("</td></tr>");
            }
            h.Append("<tr><th>Итого</th><th></th><th>").Append(N(watts / 1000, "0.00")).Append("</th><th></th><th>").Append(N(total)).Append("</th></tr></table>");
            if (missing) h.Append("<p class=\"no\">Не для всех позиций указана цена: итоговая сумма неполная.</p>");
            h.Append("<p>Только светильники. Опоры, кабель, управление и монтаж не включены.</p></section>");
        }

        static void Row(StringBuilder h, string name, string value, string norm, bool ok)
        {
            h.Append("<tr><td>").Append(name).Append("</td><td class=\"").Append(ok ? "ok\">✔ " : "no\">✘ ")
             .Append(value).Append("</td><td>").Append(norm).Append("</td></tr>");
        }

        static void Plan(StringBuilder h, Area a, Result r)
        {
            double pad = a.layout == Layout.Masts ? a.mastOffset + 1 : 0.2;
            double s = 800 / (a.length + 2 * pad);
            h.Append("<svg width=\"800\" height=\"").Append(N((a.width + 2 * pad) * s)).Append("\" viewBox=\"0 0 800 ")
             .Append(N((a.width + 2 * pad) * s)).Append("\">");
            double top = Math.Max(1, a.targetLux * 1.5);
            for (int j = 0; j < r.ny; j++)
                for (int i = 0; i < r.nx; i++)
                {
                    double e = r.lux[j * r.nx + i], cr, cg, cb;
                    if (double.IsNaN(e)) continue;
                    Color(e / top, out cr, out cg, out cb);
                    double x = (pad + r.x0 + i * r.dx) * s, y = (pad + a.width - r.y0 - (j + 1) * r.dy) * s;
                    h.Append("<rect x=\"").Append(N(x, "0.#")).Append("\" y=\"").Append(N(y, "0.#")).Append("\" width=\"").Append(N(r.dx * s + 0.5, "0.#"))
                     .Append("\" height=\"").Append(N(r.dy * s + 0.5, "0.#")).Append("\" fill=\"rgb(").Append(N(cr * 255)).Append(',').Append(N(cg * 255)).Append(',').Append(N(cb * 255)).Append(")\"/>");
                    if (r.nx <= 24 && r.ny <= 24)
                        h.Append("<text x=\"").Append(N(x + r.dx * s / 2, "0.#")).Append("\" y=\"").Append(N(y + r.dy * s / 2 + 3, "0.#"))
                         .Append("\" font-size=\"10\" text-anchor=\"middle\" fill=\"#fff\" stroke=\"#000\" stroke-width=\"2\" paint-order=\"stroke\">").Append(N(e)).Append("</text>");
                }
            h.Append("<polygon points=\"");
            foreach (var p in Geometry.Outline(a)) h.Append(N((pad + p.x) * s, "0.#")).Append(',').Append(N((pad + a.width - p.y) * s, "0.#")).Append(' ');
            h.Append("\" fill=\"none\" stroke=\"#000\" stroke-width=\"2\"/>");
            foreach (var o in a.obstacles)
                h.Append("<rect x=\"").Append(N((pad + o.min.x) * s, "0.#")).Append("\" y=\"").Append(N((pad + a.width - o.max.y) * s, "0.#")).Append("\" width=\"").Append(N((o.max.x - o.min.x) * s, "0.#"))
                 .Append("\" height=\"").Append(N((o.max.y - o.min.y) * s, "0.#")).Append("\" fill=\"#888\" stroke=\"#000\"/>");
            foreach (var f in a.fixtures)
                h.Append("<circle cx=\"").Append(N((pad + f.position.x) * s, "0.#")).Append("\" cy=\"").Append(N((pad + a.width - f.position.y) * s, "0.#"))
                 .Append("\" r=\"4\" fill=\"#fff\" stroke=\"#000\"/>");
            h.Append("</svg>");
        }
    }
}
