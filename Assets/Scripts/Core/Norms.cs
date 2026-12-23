using System.Collections.Generic;

namespace LightCalc
{
    public class Norm
    {
        public string name;
        public double lux, uniformity, ugr; // ugr = 0 - не нормируется
        public double length, width, height, workPlane;
        public AreaKind kind;
        public Layout layout;
        public string luminaire;
    }

    /// <summary>
    /// Ориентировочные значения по EN 12464-1 (помещения) и EN 12193 (спорт).
    /// Перед сдачей проекта сверяйте с действующей редакцией стандарта и СП РК.
    /// </summary>
    public static class Norms
    {
        static Norm Room(string name, double lux, double u0, double ugr, double l, double w, double h, double wp, string lum)
        {
            return new Norm { name = name, lux = lux, uniformity = u0, ugr = ugr, length = l, width = w, height = h, workPlane = wp, kind = AreaKind.Room, layout = Layout.CeilingGrid, luminaire = lum };
        }

        static Norm Hall(string name, double lux, double u0, double l, double w, double h)
        {
            return new Norm { name = name, lux = lux, uniformity = u0, ugr = 0, length = l, width = w, height = h, workPlane = 0, kind = AreaKind.Room, layout = Layout.SportIndoor, luminaire = "Тест: колокол, 150 Вт" };
        }

        static Norm Field(string name, double lux, double u0, double l, double w, double mast)
        {
            return new Norm { name = name, lux = lux, uniformity = u0, ugr = 0, length = l, width = w, height = mast, workPlane = 0, kind = AreaKind.Outdoor, layout = Layout.Masts, luminaire = l < 50 ? "Тест: прожектор 90°, 200 Вт" : lux >= 200 ? "Тест: прожектор 30°, 1200 Вт" : "Тест: прожектор 60°, 500 Вт" };
        }

        public static readonly List<Norm> All = Create();

        static List<Norm> Create()
        {
            const string panel = "Тест: панель 600x600, 36 Вт", down = "Тест: даунлайт, 15 Вт", bay = "Тест: колокол, 150 Вт";
            var n = new List<Norm>
            {
                Room("Офис", 500, 0.6, 19, 6, 5, 3, 0.75, panel),
                Room("Переговорная", 500, 0.6, 19, 7, 5, 3, 0.75, panel),
                Room("Класс / аудитория", 500, 0.6, 19, 9, 7, 3.2, 0.75, panel),
                Room("Коридор", 100, 0.4, 28, 12, 2, 2.8, 0, down),
                Room("Лестница", 100, 0.4, 25, 5, 3, 3, 0, panel),
                Room("Торговый зал", 300, 0.4, 22, 15, 10, 4, 0.75, panel),
                Room("Жилая комната", 150, 0.4, 0, 5, 4, 2.7, 0.75, down),
                Room("Склад", 100, 0.4, 25, 24, 12, 8, 0, bay),
                Room("Производство (средняя точность)", 300, 0.6, 25, 24, 12, 6, 0.85, bay),
            };
            Sport(n, "Зал: баскетбол/волейбол/гандбол", new double[] { 750, 500, 200 }, new[] { 0.7, 0.7, 0.5 }, 28, 15, 9, false);
            Sport(n, "Зал: теннис", new double[] { 750, 500, 300 }, new[] { 0.7, 0.7, 0.5 }, 24, 11, 10, false);
            Sport(n, "Футбол", new double[] { 500, 200, 75 }, new[] { 0.7, 0.6, 0.5 }, 105, 68, 30, true);
            Sport(n, "Теннис открытый", new double[] { 500, 300, 200 }, new[] { 0.7, 0.7, 0.6 }, 24, 11, 12, true);
            Sport(n, "Баскетбол открытый", new double[] { 500, 200, 75 }, new[] { 0.7, 0.6, 0.5 }, 28, 15, 12, true);
            return n;
        }

        static void Sport(List<Norm> n, string name, double[] lux, double[] u, double l, double w, double h, bool outdoor)
        {
            string[] cls = { "I", "II", "III" };
            for (int i = 0; i < 3; i++)
            {
                var title = name + ", класс " + cls[i];
                n.Add(outdoor ? Field(title, lux[i], u[i], l, w, h) : Hall(title, lux[i], u[i], l, w, h));
            }
        }

        public static Area CreateArea(Norm n)
        {
            var a = new Area();
            a.name = n.name;
            Apply(a, n);
            a.length = n.length; a.width = n.width; a.height = n.height;
            a.mountHeight = n.height;
            a.mastOffset = n.length > 60 ? 8 : 4;
            a.masts = n.length > 60 ? 4 : 6;
            a.luminaire = n.luminaire;
            return a;
        }

        public static void Apply(Area a, Norm n)
        {
            a.norm = n.name;
            a.targetLux = n.lux; a.minUniformity = n.uniformity; a.maxUgr = n.ugr;
            a.workPlane = n.workPlane; a.kind = n.kind; a.layout = n.layout;
        }
    }
}
