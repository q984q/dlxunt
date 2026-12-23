using System;
using System.Collections.Generic;

namespace LightCalc
{
    public class Variant
    {
        public string luminaire;
        public Area trial;       // расстановка этого варианта
        public Result result;
        public double cost;      // стоимость светильников, 0 - цена не задана
    }

    /// <summary>Подбор оборудования: пробная расстановка каждым светильником и сравнение.</summary>
    public static class Selector
    {
        /// <summary>null, если светильник явно не подходит по мощности или расчёт невозможен.</summary>
        public static Variant Try(Project project, Area area, Luminaire lum, IList<Luminaire> library)
        {
            if (lum.flux <= 0) return null;
            double estimate = area.targetLux * Geometry.PlanArea(area) / (lum.flux * area.maintenance);
            // слишком слабый (сотни штук) или слишком мощный (один перекрывает норму в разы)
            if (estimate > (area.layout == Layout.SportIndoor ? 80 : 150) || estimate < 0.15) return null;
            var trial = area.Trial(lum.name);
            try
            {
                var result = Designer.AutoPlace(trial, library);
                double cost = project.PriceOf(lum.name) * trial.fixtures.Count;
                return new Variant { luminaire = lum.name, trial = trial, result = result, cost = cost };
            }
            catch (ArgumentException) { return null; }
        }

        /// <summary>Сначала прошедшие по нормам; затем по цене (если задана у обоих), иначе по мощности.</summary>
        public static void Sort(List<Variant> variants)
        {
            variants.Sort((a, b) =>
            {
                if (a.result.Ok != b.result.Ok) return a.result.Ok ? -1 : 1;
                if (a.cost > 0 && b.cost > 0 && a.cost != b.cost) return a.cost.CompareTo(b.cost);
                return a.result.watts.CompareTo(b.result.watts);
            });
        }
    }
}
