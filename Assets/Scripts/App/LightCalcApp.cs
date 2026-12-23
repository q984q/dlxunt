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
            inputs.Clear();
            view.Focus(Current);
            if (Current.fixtures.Count == 0) Run(true); else Run(false);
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
            if (scene != null && scene.area == Current && !stale) view.Show(Current, scene, mode, fixtureIndex);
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
            if (busy || result == null || Input.mousePosition.x <= view.panelWidth || !Input.GetMouseButtonDown(0)) return;
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            V3 p;
            if ((!shift && !ctrl) || fixtureIndex >= Current.fixtures.Count || !view.FloorPoint(out p)) return;
            var f = Current.fixtures[fixtureIndex];
            if (shift) f.aim = p;
            else
            {
                f.aim = f.aim + new V3(p.x - f.position.x, p.y - f.position.y, 0);
                f.position = new V3(p.x, p.y, f.position.z);
            }
            Run(false);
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
            if (choosingNorm) NormChooser();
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
            if (busy) GUILayout.Label("<b>Считаю...</b>", Rich());
            if (message.Length > 0) GUILayout.Label(message);
            Results();

            Header("Настройки");
            a.name = Text("Название", a.name);
            Number("Длина, м", ref a.length, 1, 300);
            Number("Ширина, м", ref a.width, 1, 300);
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

            Header("Светильник");
            if (GUILayout.Button(a.luminaire)) choosingLum = true;
            if (GUILayout.Button("Загрузить IES / LDT")) Files.Open(gameObject, "OnPhotometry", ".ies,.ldt");
            if (GUILayout.Button("Расставить и направить по нормам", GUILayout.Height(34))) Run(true);
            if (GUILayout.Button(stale ? "Пересчитать (есть изменения)" : "Пересчитать")) Run(false);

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
            Number("Поворот, °", ref f.rotation, 0, 360);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Заменить тип")) { f.luminaire = a.luminaire; Run(false); }
            if (GUILayout.Button("Удалить")) { a.fixtures.RemoveAt(fixtureIndex); inputs.Clear(); Run(false); }
            GUILayout.EndHorizontal();
        }

        void Obstacles(Area a)
        {
            Header("Препятствия (только тень)");
            if (GUILayout.Button("+ Колонна в центре"))
            {
                a.obstacles.Add(new Obstacle { min = new V3(a.length / 2 - 0.3, a.width / 2 - 0.3, 0), max = new V3(a.length / 2 + 0.3, a.width / 2 + 0.3, a.height) });
                inputs.Clear();
                Run(false);
            }
            for (int i = 0; i < a.obstacles.Count; i++)
            {
                var o = a.obstacles[i];
                GUILayout.Label("Объект " + (i + 1));
                Number("X от", ref o.min.x, 0, 300, "o" + i);
                Number("X до", ref o.max.x, 0, 300, "o" + i);
                Number("Y от", ref o.min.y, 0, 300, "o" + i);
                Number("Y до", ref o.max.y, 0, 300, "o" + i);
                Number("Высота", ref o.max.z, 0, 50, "o" + i);
                if (GUILayout.Button("Убрать объект")) { a.obstacles.RemoveAt(i); inputs.Clear(); Run(false); break; }
            }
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
                stale = true;
            }
        }
    }
}
