using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace LightCalc.App
{
    /// <summary>Интерфейс приложения. Создаётся сам при запуске - настраивать сцену не нужно.</summary>
    public class LightCalcApp : MonoBehaviour
    {
        const string SaveKey = "lightcalc.project";
        const float PanelWidth = 370;

        Project project;
        List<Luminaire> library;
        int areaIndex, fixtureIndex;
        Scene scene;
        Result result;
        View3D view;
        ViewMode mode = ViewMode.FalseColor;
        string message = "";
        bool busy, stale, choosingNorm, choosingLum;
        Vector2 scroll, chooserScroll;
        readonly Dictionary<string, string> inputs = new Dictionary<string, string>();

        enum Tool { None, Trace, Calibrate, Box }
        Tool tool;
        readonly List<V3> points = new List<V3>();
        List<List<V3>> contours = new List<List<V3>>();
        double knownDistance = 5, boxHeight = 1;
        Vector3 pressedAt;
        readonly List<Variant> variants = new List<Variant>();
        bool choosingVariant, autoRecalculate = true;
        float changedAt;
        string progress = "";

        Area Current { get { return project.areas[areaIndex]; } }
        float Scale { get { return Mathf.Max(1, Screen.height / 800f); } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            new GameObject("LightCalc").AddComponent<LightCalcApp>();
        }

        void Start()
        {
            view = gameObject.AddComponent<View3D>();
            var json = PlayerPrefs.GetString(SaveKey, "");
            try { if (json.Length > 0) project = JsonUtility.FromJson<Project>(json); }
            catch (Exception e) { Debug.LogWarning(e.Message); }
            if (project == null || project.areas.Count == 0)
            {
                project = new Project();
                project.areas.Add(Norms.CreateArea(Norms.All[0]));
            }
            LoadLibrary();
            Select(0);
        }

        void LoadLibrary()
        {
            library = Luminaire.Samples();
            foreach (var f in project.files)
            {
                try { library.Add(PhotometryParser.Parse(f.name, f.text)); }
                catch (Exception e) { message = f.name + ": " + e.Message; }
            }
        }

        void Select(int i)
        {
            areaIndex = Mathf.Clamp(i, 0, project.areas.Count - 1);
            fixtureIndex = 0;
            choosingVariant = false;
            variants.Clear();
            inputs.Clear();
            tool = Tool.None;
            points.Clear();
            view.planMode = false;
            scene = null;
            result = null;
            view.Focus(Current);
            if (Current.fixtures.Count == 0) Run(true); else Run(false);
        }

        void MarkChanged()
        {
            stale = true;
            changedAt = Time.unscaledTime;
        }

        IEnumerator SelectEquipment()
        {
            busy = true;
            variants.Clear();
            var area = Current;
            for (int i = 0; i < library.Count; i++)
            {
                progress = "Подбираю: " + (i + 1) + " из " + library.Count + " - " + library[i].name;
                yield return null;
                yield return null;
                try
                {
                    var v = Selector.Try(project, area, library[i], library);
                    if (v != null) variants.Add(v);
                }
                catch (Exception e) { Debug.LogException(e); }
            }
            Selector.Sort(variants);
            progress = "";
            choosingVariant = true;
            busy = false;
        }

        IEnumerator CalculateAll()
        {
            busy = true;
            int done = 0;
            var failed = new List<string>();
            foreach (var a in project.areas)
            {
                progress = "Считаю: " + a.name;
                yield return null;
                yield return null;
                try
                {
                    var r = a.fixtures.Count == 0 ? Designer.AutoPlace(a, library) : new Scene(a, library).Calculate();
                    if (r.Ok) done++; else failed.Add(a.name);
                }
                catch (Exception e) { failed.Add(a.name + " (" + e.Message + ")"); }
            }
            progress = "";
            busy = false;
            message = "Соответствуют нормам: " + done + " из " + project.areas.Count
                + (failed.Count > 0 ? "\nНе проходят: " + string.Join(", ", failed.ToArray()) : "");
            Run(false);
        }

        void VariantChooser()
        {
            Header("Подбор для: " + Current.name);
            if (GUILayout.Button("Закрыть")) choosingVariant = false;
            if (variants.Count == 0) GUILayout.Label("Ни один светильник не подходит по мощности. Загрузите другие IES/LDT.");
            else GUILayout.Label("Сверху лучшие: по цене, а без цены - по мощности. Нажмите, чтобы применить.");
            foreach (var v in variants)
            {
                var r = v.result;
                var title = (r.Ok ? "Проходит: " : "НЕ проходит: ") + v.luminaire + "\n"
                    + v.trial.fixtures.Count + " шт, " + (r.watts / 1000).ToString("0.00") + " кВт, " + r.average.ToString("0") + " лк, U0 " + r.uniformity.ToString("0.00")
                    + (v.cost > 0 ? "\n" + v.cost.ToString("N0") + " тг" : "");
                if (GUILayout.Button(title))
                {
                    Current.luminaire = v.luminaire;
                    Current.fixtures = v.trial.fixtures;
                    choosingVariant = false;
                    message = "Применён: " + v.luminaire;
                    inputs.Clear();
                    fixtureIndex = 0;
                    Run(false);
                }
            }
        }

        void Run(bool auto)
        {
            if (!busy) StartCoroutine(Calculate(auto));
        }

        IEnumerator Calculate(bool auto)
        {
            busy = true;
            yield return null;
            yield return null; // даём показать надпись "Считаю"
            try
            {
                Result placed = auto ? Designer.AutoPlace(Current, library) : null;
                scene = new Scene(Current, library);
                result = scene.Calculate();
                if (placed != null) result.warnings = placed.warnings; // сохраняем замечания автоподбора
                if (auto) message = "Расставлено светильников: " + Current.fixtures.Count;
                stale = false;
                inputs.Clear();
                Redraw();
                Store();
            }
            catch (Exception e)
            {
                result = null;
                message = e.Message;
                Debug.LogException(e);
            }
            busy = false;
        }

        void Redraw()
        {
            if (tool != Tool.None) view.ShowPlan(Current, points);
            else if (scene != null && scene.area == Current && !stale) view.Show(Current, scene, mode, fixtureIndex);
        }

        void Store()
        {
            try { PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(project)); PlayerPrefs.Save(); }
            catch (Exception e) { Debug.LogWarning("Автосохранение не удалось: " + e.Message); }
        }

        // Вызывается из файлового диалога
        public void OnPhotometry(string payload)
        {
            int cut = payload.IndexOf('\n');
            var file = new PhotometryFile { name = payload.Substring(0, cut), text = payload.Substring(cut + 1) };
            try
            {
                var lum = PhotometryParser.Parse(file.name, file.text);
                if (lum.flux <= 0) throw new FormatException("в файле нет светового потока");
                project.files.RemoveAll(f => f.name == file.name);
                project.files.Add(file);
                LoadLibrary();
                Current.luminaire = lum.name;
                message = "Загружен " + lum.name + ": " + lum.flux.ToString("0") + " лм, " + lum.watts.ToString("0.#") + " Вт";
                Store();
            }
            catch (Exception e) { message = "Не удалось прочитать файл: " + e.Message; }
        }

        public void OnProject(string payload)
        {
            try
            {
                var p = JsonUtility.FromJson<Project>(payload.Substring(payload.IndexOf('\n') + 1));
                if (p == null || p.areas == null || p.areas.Count == 0) throw new FormatException("в проекте нет помещений");
                project = p;
                LoadLibrary();
                Select(0);
                message = "Проект открыт";
            }
            catch (Exception e) { message = "Не удалось открыть проект: " + e.Message; }
        }

        void Update()
        {
            view.panelWidth = PanelWidth * Scale;
            // автоматический пересчёт через секунду после последней правки
            if (autoRecalculate && stale && !busy && tool == Tool.None && !choosingVariant && Time.unscaledTime - changedAt > 1f)
            {
                stale = false;
                Run(false);
            }
            if (Input.GetMouseButtonDown(0)) pressedAt = Input.mousePosition;
            // щелчок - это отпускание без перетаскивания
            if (busy || !Input.GetMouseButtonUp(0) || Input.mousePosition.x <= view.panelWidth
                || (Input.mousePosition - pressedAt).sqrMagnitude > 25) return;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            V3 p;
            if (tool != Tool.None)
            {
                if (view.FloorPoint(out p)) AddPoint(p, shift);
                return;
            }
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (result == null || (!shift && !ctrl) || fixtureIndex >= Current.fixtures.Count || !view.FloorPoint(out p)) return;
            var f = Current.fixtures[fixtureIndex];
            if (shift) f.aim = p;
            else
            {
                f.aim = f.aim + new V3(p.x - f.position.x, p.y - f.position.y, 0);
                f.position = new V3(p.x, p.y, f.position.z);
            }
            Run(false);
        }

        void AddPoint(V3 p, bool straight)
        {
            // привязка к концам линий чертежа (8 пикселей)
            double best = view.MetersPerPixel * 8;
            var snapped = p;
            if (tool != Tool.Calibrate)
                foreach (var q in Current.underlay.lines)
                    if ((q - p).Length < best) { best = (q - p).Length; snapped = q; }
            p = snapped;
            if (straight && points.Count > 0)
            {
                var last = points[points.Count - 1];
                if (Math.Abs(p.x - last.x) > Math.Abs(p.y - last.y)) p.y = last.y; else p.x = last.x;
            }
            if (tool == Tool.Calibrate && points.Count >= 2) points.Clear();
            points.Add(p);
            if (tool == Tool.Box && points.Count == 2) { FinishBox(); return; }
            Redraw();
        }

        void StartTool(Tool t)
        {
            tool = t;
            points.Clear();
            view.planMode = true;
            view.FocusPlan(Current);
            message = "";
            Redraw();
        }

        void StopTool()
        {
            tool = Tool.None;
            points.Clear();
            view.planMode = false;
            view.Focus(Current);
            if (scene == null || stale) Run(false); else Redraw();
        }

        void FinishOutline(List<V3> outline)
        {
            try
            {
                Geometry.SetOutline(Current, outline);
                message = "Контур задан: " + Geometry.PlanArea(Current).ToString("0.#") + " м². Нажмите «Расставить и направить».";
                scene = null; result = null; stale = false;
                inputs.Clear();
                StopTool();
            }
            catch (Exception e) { message = e.Message; }
        }

        void FinishBox()
        {
            V3 a = points[0], b = points[1];
            if (Math.Abs(a.x - b.x) > 0.05 && Math.Abs(a.y - b.y) > 0.05)
            {
                Current.obstacles.Add(new Obstacle
                {
                    name = "Объект " + (Current.obstacles.Count + 1),
                    min = new V3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), 0),
                    max = new V3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), boxHeight)
                });
                MarkChanged();
            }
            StopTool();
        }

        public void OnPlanImage(string payload)
        {
            try
            {
                var data = payload.Substring(payload.IndexOf('\n') + 1);
                var probe = new Texture2D(2, 2);
                if (!probe.LoadImage(Convert.FromBase64String(data))) throw new FormatException("это не PNG или JPG");
                var u = Current.underlay;
                u.image = data;
                u.pixelWidth = probe.width;
                u.pixelHeight = probe.height;
                u.metersPerPixel = Math.Max(Current.length, Current.width) / Math.Max(probe.width, probe.height);
                u.offset = new V3();
                Destroy(probe);
                StartTool(Tool.Calibrate);
                message = "Отметьте две точки с известным расстоянием.";
            }
            catch (Exception e) { message = "Не удалось открыть план: " + e.Message; }
        }

        public void OnDxf(string payload)
        {
            try
            {
                var d = Dxf.Parse(payload.Substring(payload.IndexOf('\n') + 1));
                Current.underlay.lines = d.lines;
                Current.underlay.offset = new V3();
                Current.underlay.image = "";
                contours = d.contours;
                StartTool(Tool.Trace);
                double w = 0, h = 0;
                foreach (var p in d.lines) { w = Math.Max(w, p.x); h = Math.Max(h, p.y); }
                view.FocusExtent(w, h);
                Redraw();
                message = "Чертёж " + w.ToString("0.#") + " x " + h.ToString("0.#") + " м. Замкнутых контуров: " + d.contours.Count;
            }
            catch (Exception e) { message = "Не удалось открыть DXF: " + e.Message; }
        }

        void ToolPanel()
        {
            var u = Current.underlay;
            if (tool == Tool.Calibrate)
            {
                Header("Масштаб плана");
                GUILayout.Label("Щёлкните две точки на плане, расстояние между которыми известно.");
                Number("Расстояние, м", ref knownDistance, 0.1, 2000);
                GUI.enabled = points.Count == 2;
                if (GUILayout.Button("Применить масштаб"))
                {
                    double measured = (points[1] - points[0]).Length;
                    if (measured > 1e-6)
                    {
                        u.metersPerPixel *= knownDistance / measured;
                        view.FocusPlan(Current);
                        StartTool(Tool.Trace);
                        message = "Масштаб задан. Теперь обведите помещение.";
                    }
                }
                GUI.enabled = true;
            }
            else if (tool == Tool.Trace)
            {
                Header("Контур помещения или крыши");
                GUILayout.Label("Щёлкайте по углам по порядку. С Shift стена будет ровно по горизонтали или вертикали.");
                GUILayout.Label("Точек: " + points.Count);
                if (GUILayout.Button("Убрать последнюю") && points.Count > 0) { points.RemoveAt(points.Count - 1); Redraw(); }
                GUI.enabled = points.Count >= 3;
                if (GUILayout.Button("Готово", GUILayout.Height(34))) FinishOutline(new List<V3>(points));
                GUI.enabled = true;
                for (int i = 0; i < contours.Count && i < 30; i++)
                    if (GUILayout.Button("Из DXF: контур " + (i + 1) + ", " + Math.Abs(Geometry.SignedArea(contours[i])).ToString("0.#") + " м²"))
                    {
                        var moved = new List<V3>();
                        foreach (var p in contours[i]) moved.Add(p + u.offset);
                        FinishOutline(moved);
                        break;
                    }
            }
            else
            {
                Header("Объект");
                GUILayout.Label("Щёлкните два противоположных угла объекта.");
                Number("Высота объекта, м", ref boxHeight, 0.05, 50);
            }
            if (message.Length > 0) GUILayout.Label(message);
            if (tool != Tool.None && GUILayout.Button("Отмена")) StopTool();
        }

        void DrawingSection(Area a)
        {
            Header("Чертёж и форма");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Загрузить план (PNG/JPG)")) Files.Open(gameObject, "OnPlanImage", ".png,.jpg,.jpeg");
            if (GUILayout.Button("Загрузить DXF")) Files.Open(gameObject, "OnDxf", ".dxf");
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Начертить контур мышью")) StartTool(Tool.Trace);
            if (a.underlay.image.Length > 0 && GUILayout.Button("Изменить масштаб плана")) StartTool(Tool.Calibrate);
            if ((a.underlay.image.Length > 0 || a.underlay.lines.Count > 0) && GUILayout.Button("+ Ещё помещение с этого чертежа"))
            {
                var copy = JsonUtility.FromJson<Area>(JsonUtility.ToJson(a));
                copy.name = a.name + " (" + (project.areas.Count + 1) + ")";
                copy.fixtures.Clear();
                copy.obstacles.Clear();
                project.areas.Add(copy);
                areaIndex = project.areas.Count - 1;
                scene = null; result = null;
                inputs.Clear();
                StartTool(Tool.Trace);
            }
            if (a.outline.Count > 0 && GUILayout.Button("Сделать снова прямоугольным"))
            {
                a.outline.Clear();
                a.fixtures.Clear();
                MarkChanged();
                inputs.Clear();
                Run(false);
            }
            if (a.kind != AreaKind.Room) return;
            GUILayout.Label("Крыша (конёк идёт вдоль длины):");
            var roof = (Roof)GUILayout.Toolbar((int)a.roof, new[] { "Плоская", "Односкатная", "Двускатная" });
            if (roof != a.roof)
            {
                a.roof = roof;
                if (a.ridgeHeight <= a.height) a.ridgeHeight = a.height + 1.5;
                MarkChanged();
                inputs.Clear();
            }
            if (a.roof != Roof.Flat) Number("Верх крыши, м", ref a.ridgeHeight, a.height, 60);
        }

        void OnGUI()
        {
            float s = Scale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1));
            float height = Screen.height / s;
            GUI.Box(new Rect(0, 0, PanelWidth, height), GUIContent.none);
            GUILayout.BeginArea(new Rect(8, 8, PanelWidth - 16, height - 16));
            scroll = GUILayout.BeginScrollView(scroll);
            GUI.enabled = !busy;
            if (tool != Tool.None) ToolPanel();
            else if (choosingVariant) VariantChooser();
            else if (choosingNorm) NormChooser();
            else if (choosingLum) LumChooser();
            else MainPanel();
            GUI.enabled = true;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            Legend(Screen.width / s, height);
        }

        void MainPanel()
        {
            GUILayout.Label("<b>Расчёт освещения</b>", Rich());
            project.name = Text("Проект", project.name);
            project.client = Text("Заказчик", project.client);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Открыть")) Files.Open(gameObject, "OnProject", ".json");
            if (GUILayout.Button("Сохранить")) { Store(); message = Files.Save("project.json", JsonUtility.ToJson(project, true)); }
            if (GUILayout.Button("Отчёт")) MakeReport();
            GUILayout.EndHorizontal();

            Header("Помещения и площадки");
            for (int i = 0; i < project.areas.Count; i++)
                if (GUILayout.Toggle(i == areaIndex, (i + 1) + ". " + project.areas[i].name, GUI.skin.button) && i != areaIndex) { Select(i); return; }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("+ Добавить")) choosingNorm = true;
            GUI.enabled = !busy && project.areas.Count > 1;
            if (GUILayout.Button("Удалить")) { project.areas.RemoveAt(areaIndex); Select(areaIndex); return; }
            GUI.enabled = !busy;
            GUILayout.EndHorizontal();

            var a = Current;
            if (busy) GUILayout.Label("<b>" + (progress.Length > 0 ? progress : "Считаю...") + "</b>", Rich());
            if (message.Length > 0) GUILayout.Label(message);
            Results();

            Header("Настройки");
            a.name = Text("Название", a.name);
            if (a.outline.Count == 0)
            {
                Number("Длина, м", ref a.length, 1, 300);
                Number("Ширина, м", ref a.width, 1, 300);
            }
            else GUILayout.Label("Контур по чертежу: " + Geometry.PlanArea(a).ToString("0.#") + " м²");
            if (a.kind == AreaKind.Room) Number("Высота потолка, м", ref a.height, 2, 50);
            Number("Высота подвеса, м", ref a.mountHeight, 1, 80);
            Number("Расчётная плоскость, м", ref a.workPlane, 0, 5);
            Number("Коэфф. эксплуатации", ref a.maintenance, 0.3, 1);
            Number("Норма Em, лк", ref a.targetLux, 1, 5000);
            Number("Норма U0", ref a.minUniformity, 0, 0.9);
            if (a.kind == AreaKind.Room)
            {
                Number("Норма UGR (0 - нет)", ref a.maxUgr, 0, 40);
                Number("Отражение потолка", ref a.rhoCeiling, 0, 0.9);
                Number("Отражение стен", ref a.rhoWalls, 0, 0.9);
                Number("Отражение пола", ref a.rhoFloor, 0, 0.9);
            }
            if (a.layout == Layout.Masts)
            {
                double masts = a.masts;
                Number("Количество мачт", ref masts, 4, 12);
                a.masts = (int)masts;
                Number("Вынос мачт, м", ref a.mastOffset, 0, 40);
            }

            DrawingSection(a);
            if (tool != Tool.None) return;

            Header("Светильник");
            if (GUILayout.Button(a.luminaire)) choosingLum = true;
            if (GUILayout.Button("Загрузить IES / LDT")) Files.Open(gameObject, "OnPhotometry", ".ies,.ldt");
            double price = project.PriceOf(a.luminaire);
            double before = price;
            Number("Цена за шт., тг", ref price, 0, 100000000, "price" + a.luminaire);
            if (price != before) project.SetPrice(a.luminaire, price);
            if (GUILayout.Button("Подобрать оборудование", GUILayout.Height(34))) StartCoroutine(SelectEquipment());
            if (GUILayout.Button("Расставить и направить по нормам", GUILayout.Height(34))) Run(true);
            if (GUILayout.Button(stale ? "Пересчитать (есть изменения)" : "Пересчитать")) Run(false);
            autoRecalculate = GUILayout.Toggle(autoRecalculate, " пересчитывать автоматически", GUI.skin.toggle);
            if (project.areas.Count > 1 && GUILayout.Button("Рассчитать все помещения")) StartCoroutine(CalculateAll());

            FixtureEditor(a);
            Obstacles(a);

            Header("Вид");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(mode == ViewMode.FalseColor ? "Показать как вживую" : "Показать люксы цветом"))
            {
                mode = mode == ViewMode.FalseColor ? ViewMode.Realistic : ViewMode.FalseColor;
                Redraw();
            }
            if (GUILayout.Button("Сверху")) view.TopView();
            if (GUILayout.Button("Сбросить")) view.Focus(a);
            GUILayout.EndHorizontal();
            GUILayout.Label("Мышь: левая - вращать, правая - двигать, колесо - масштаб.\nShift+клик - направить выбранный светильник.\nCtrl+клик - переместить его.");
        }

        void Results()
        {
            if (result == null) return;
            var a = Current;
            Header(stale ? "Результат (устарел)" : "Результат");
            Line("Em", result.average.ToString("0") + " лк  (≥ " + a.targetLux + ")", result.luxOk);
            Line("U0", result.uniformity.ToString("0.00") + "  (≥ " + a.minUniformity + ")", result.uniformityOk);
            if (a.maxUgr > 0 && a.kind == AreaKind.Room) Line("UGR (оценка)", result.ugr.ToString("0.0") + "  (≤ " + a.maxUgr + ")", result.ugrOk);
            GUILayout.Label("Emin " + result.min.ToString("0") + " / Emax " + result.max.ToString("0") + " лк\n"
                + a.fixtures.Count + " шт., " + result.watts.ToString("0") + " Вт, " + result.wattsPerM2.ToString("0.0") + " Вт/м²");
            foreach (var w in result.warnings) GUILayout.Label("<color=orange>" + w + "</color>", Rich());
        }

        void Line(string name, string value, bool ok)
        {
            GUILayout.Label(name + ": <color=" + (ok ? "#55dd66>" : "#ff6655>") + value + (ok ? " - норма" : " - НЕ ВЫПОЛНЕНО") + "</color>", Rich());
        }

        void FixtureEditor(Area a)
        {
            Header("Ручная правка (" + a.fixtures.Count + " шт.)");
            if (GUILayout.Button("+ Добавить светильник"))
            {
                var p = new V3(a.length / 2, a.width / 2, a.mountHeight - 0.02);
                if (a.kind == AreaKind.Room) p.z = Math.Min(a.mountHeight, Geometry.CeilingAt(a, p.x, p.y)) - 0.02;
                a.fixtures.Add(new Fixture { position = p, aim = new V3(p.x, p.y, 0), luminaire = a.luminaire });
                fixtureIndex = a.fixtures.Count - 1;
                inputs.Clear();
                Run(false);
            }
            if (a.fixtures.Count == 0) return;
            fixtureIndex = Mathf.Clamp(fixtureIndex, 0, a.fixtures.Count - 1);
            GUILayout.BeginHorizontal();
            int previous = fixtureIndex;
            if (GUILayout.Button("<")) fixtureIndex = (fixtureIndex + a.fixtures.Count - 1) % a.fixtures.Count;
            GUILayout.Label("№ " + (fixtureIndex + 1));
            if (GUILayout.Button(">")) fixtureIndex = (fixtureIndex + 1) % a.fixtures.Count;
            GUILayout.EndHorizontal();
            if (previous != fixtureIndex) { inputs.Clear(); Redraw(); }

            var f = a.fixtures[fixtureIndex];
            Number("X, м", ref f.position.x, -100, 400);
            Number("Y, м", ref f.position.y, -100, 400);
            Number("Высота, м", ref f.position.z, 0.5, 80);
            Number("Прицел X, м", ref f.aim.x, -100, 400);
            Number("Прицел Y, м", ref f.aim.y, -100, 400);
            Number("Прицел Z, м", ref f.aim.z, 0, 80);
            Number("Поворот, °", ref f.rotation, 0, 360);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Заменить тип")) { f.luminaire = a.luminaire; Run(false); }
            if (GUILayout.Button("Удалить")) { a.fixtures.RemoveAt(fixtureIndex); inputs.Clear(); Run(false); }
            GUILayout.EndHorizontal();
        }

        void Obstacles(Area a)
        {
            Header("Объекты: стеллажи, столы, здания");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Начертить на плане")) StartTool(Tool.Box);
            if (GUILayout.Button("+ В центре"))
            {
                a.obstacles.Add(new Obstacle { name = "Объект " + (a.obstacles.Count + 1), min = new V3(a.length / 2 - 0.5, a.width / 2 - 0.5, 0), max = new V3(a.length / 2 + 0.5, a.width / 2 + 0.5, 1) });
                inputs.Clear();
                Run(false);
            }
            GUILayout.EndHorizontal();
            for (int i = 0; i < a.obstacles.Count; i++)
            {
                var o = a.obstacles[i];
                o.name = Text("Название", o.name);
                Number("X от", ref o.min.x, 0, 1000, "o" + i);
                Number("X до", ref o.max.x, 0, 1000, "o" + i);
                Number("Y от", ref o.min.y, 0, 1000, "o" + i);
                Number("Y до", ref o.max.y, 0, 1000, "o" + i);
                Number("Низ", ref o.min.z, 0, 80, "o" + i);
                Number("Верх", ref o.max.z, 0, 80, "o" + i);
                if (GUILayout.Button("Убрать объект")) { a.obstacles.RemoveAt(i); inputs.Clear(); Run(false); break; }
            }
            if (result == null || result.objects.Count == 0) return;
            GUILayout.Label("Освещённость поверхностей (средняя / мин.):");
            foreach (var r in result.objects) GUILayout.Label(r.name + " - " + r.average.ToString("0") + " / " + r.min.ToString("0") + " лк");
        }

        void NormChooser()
        {
            Header("Что добавить?");
            if (GUILayout.Button("Отмена")) choosingNorm = false;
            foreach (var n in Norms.All)
                if (GUILayout.Button(n.name + " - " + n.lux + " лк"))
                {
                    choosingNorm = false;
                    project.areas.Add(Norms.CreateArea(n));
                    Select(project.areas.Count - 1);
                }
        }

        void LumChooser()
        {
            Header("Выберите светильник");
            if (GUILayout.Button("Отмена")) choosingLum = false;
            GUILayout.Label("«Тест» - условные модели. Для клиента загружайте IES/LDT производителя.");
            foreach (var l in library)
                if (GUILayout.Button(l.name + "\n" + l.flux.ToString("0") + " лм, " + l.watts.ToString("0.#") + " Вт"))
                {
                    Current.luminaire = l.name;
                    choosingLum = false;
                }
        }

        void MakeReport()
        {
            try
            {
                foreach (var a in project.areas)
                    if (a.fixtures.Count == 0) Designer.AutoPlace(a, library);
                message = Files.Save("report.html", Report.Html(project, library));
            }
            catch (Exception e) { message = e.Message; }
        }

        void Legend(float width, float height)
        {
            if (mode != ViewMode.FalseColor || result == null) return;
            double top = Math.Max(1, Current.targetLux * 1.5);
            float x = width - 90, y = height - 250;
            var old = GUI.color;
            for (int i = 0; i <= 10; i++)
            {
                double r, g, b;
                Report.Color(i / 10.0, out r, out g, out b);
                GUI.color = new Color((float)r, (float)g, (float)b);
                GUI.DrawTexture(new Rect(x, y + (10 - i) * 20, 18, 20), Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(new Rect(x + 24, y + (10 - i) * 20, 70, 22), (top * i / 10).ToString("0") + (i == 10 ? "+ лк" : " лк"));
            }
        }

        static GUIStyle rich;
        static GUIStyle Rich()
        {
            if (rich == null) rich = new GUIStyle(GUI.skin.label) { richText = true };
            return rich;
        }

        static void Header(string text)
        {
            GUILayout.Space(8);
            GUILayout.Label("<b>" + text + "</b>", Rich());
        }

        static string Text(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(80));
            value = GUILayout.TextField(value ?? "");
            GUILayout.EndHorizontal();
            return value;
        }

        void Number(string label, ref double value, double min, double max, string scope = "")
        {
            var key = scope + label;
            string shown;
            if (!inputs.TryGetValue(key, out shown)) shown = value.ToString("0.##", CultureInfo.InvariantCulture);
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(200));
            var typed = GUILayout.TextField(shown);
            GUILayout.EndHorizontal();
            if (typed == shown) return;
            inputs[key] = typed;
            double v;
            if (double.TryParse(typed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= min && v <= max)
            {
                value = v;
                MarkChanged();
            }
        }
    }
}
