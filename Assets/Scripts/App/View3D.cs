using System;
using System.Collections.Generic;
using UnityEngine;

namespace LightCalc.App
{
    public enum ViewMode { FalseColor, Realistic }

    /// <summary>3D-вид. Цвета поверхностей - это рассчитанные люксы, источники света Unity не используются.</summary>
    public class View3D : MonoBehaviour
    {
        public float panelWidth; // пиксели слева, занятые интерфейсом
        public Camera cam;
        public bool planMode; // черчение: вид строго сверху
        Texture2D planTexture;
        string planSource;
        Material planMaterial;

        Material material;
        Transform root;
        readonly List<Face> faces = new List<Face>();
        Vector3 target;
        float yaw = 30, pitch = 50, distance = 15;
        Vector3 lastMouse;

        class Face
        {
            public GameObject go;
            public Vector3 center, inward;
        }

        public static Vector3 ToUnity(V3 v)
        {
            return new Vector3((float)v.x, (float)v.z, (float)v.y);
        }

        void Awake()
        {
            var go = new GameObject("Camera");
            cam = go.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.09f, 0.1f, 0.12f);
            cam.farClipPlane = 5000;
            material = new Material(Resources.Load<Shader>("VertexColor"));
        }

        public void Focus(Area a)
        {
            target = ToUnity(new V3(a.length / 2, a.width / 2, 0));
            double size = Math.Max(a.length, a.width) + (a.layout == Layout.Masts ? 2 * a.mastOffset : 0);
            distance = (float)Math.Max(size * 1.4, a.height * 2.5);
            yaw = 20; pitch = 50;
        }

        public void FocusExtent(double w, double h)
        {
            target = ToUnity(new V3(w / 2, h / 2, 0));
            distance = (float)(Math.Max(w, h) * 1.4);
            TopView();
        }

        public void TopView() { yaw = 0; pitch = 89.9f; }

        void Clear()
        {
            if (root != null)
            {
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true)) Destroy(mf.sharedMesh);
                Destroy(root.gameObject);
            }
            faces.Clear();
            root = new GameObject("Area").transform;
        }

        static float Unit(Area a) { return (float)Math.Max(0.12, Math.Max(a.length, a.width) / 120); }

        public void Show(Area a, Scene scene, ViewMode mode, int selected)
        {
            Clear();
            bool outdoor = a.kind == AreaKind.Outdoor;
            var outline = Geometry.Outline(a);
            var up = new V3(0, 0, 1);

            Color floor = outdoor ? new Color(0.35f, 0.75f, 0.3f) : new Color(0.85f, 0.7f, 0.5f);
            double step = Math.Max(a.length, a.width) / (outdoor ? 70 : 45);
            double ridge = a.roof == Roof.Gable ? a.width / 2 : double.NaN;
            var triangles = Geometry.Triangles(outline, step, ridge);
            Lit(a, scene, mode, triangles, p => p, p => up, floor, a.rhoFloor, null);
            if (!outdoor)
            {
                Lit(a, scene, mode, triangles, p => new V3(p.x, p.y, Geometry.CeilingAt(a, p.x, p.y)),
                    c => Geometry.CeilingNormal(a, c.y), Color.white, a.rhoCeiling, Geometry.CeilingNormal(a, 0));
                Walls(a, scene, mode, outline, step);
            }

            foreach (var o in a.obstacles) ObjectFaces(a, scene, mode, o);

            float unit = Unit(a);
            for (int i = 0; i < a.fixtures.Count; i++)
            {
                var f = a.fixtures[i];
                var p = ToUnity(f.position);
                var dir = (ToUnity(f.aim) - p).normalized;
                var rotation = dir.sqrMagnitude > 0 ? Quaternion.FromToRotation(Vector3.down, dir) : Quaternion.identity;
                Box(p, new Vector3(unit * 2, unit * 0.5f, unit * 2), rotation, i == selected ? Color.magenta : new Color(1f, 0.97f, 0.75f));
                if (i == selected) Line(p, ToUnity(f.aim), unit * 0.25f, Color.magenta);
            }
            if (a.layout == Layout.Masts)
                foreach (var m in Designer.Mounts(a))
                    Line(ToUnity(new V3(m.x, m.y, 0)), ToUnity(m), unit, new Color(0.6f, 0.62f, 0.65f));
        }

        void Walls(Area a, Scene scene, ViewMode mode, List<V3> outline, double step)
        {
            var wall = new Color(0.95f, 0.94f, 0.9f);
            double orientation = Math.Sign(Geometry.SignedArea(outline));
            for (int k = 0; k < outline.Count; k++)
            {
                V3 start = outline[k], end = outline[(k + 1) % outline.Count], edge = end - start;
                if (edge.Length < 1e-6) continue;
                var normal = new V3(-edge.y, edge.x, 0) * (orientation / edge.Length);
                int n = Math.Max(2, (int)Math.Ceiling(edge.Length / step));
                var stops = new List<double>();
                for (int i = 0; i <= n; i++) stops.Add((double)i / n);
                if (a.roof == Roof.Gable && Math.Abs(edge.y) > 1e-9)
                {
                    double t = (a.width / 2 - start.y) / edge.y;
                    if (t > 0 && t < 1) { stops.Add(t); stops.Sort(); }
                }
                var triangles = new List<V3[]>();
                for (int i = 0; i + 1 < stops.Count; i++)
                {
                    V3 p = start + edge * stops[i], q = start + edge * stops[i + 1];
                    double hp = Geometry.CeilingAt(a, p.x, p.y), hq = Geometry.CeilingAt(a, q.x, q.y);
                    int nv = Math.Max(2, (int)Math.Ceiling(Math.Max(hp, hq) / step));
                    for (int j = 0; j < nv; j++)
                    {
                        V3 a0 = new V3(p.x, p.y, hp * j / nv), a1 = new V3(p.x, p.y, hp * (j + 1) / nv);
                        V3 b0 = new V3(q.x, q.y, hq * j / nv), b1 = new V3(q.x, q.y, hq * (j + 1) / nv);
                        triangles.Add(new[] { a0, b0, b1 });
                        triangles.Add(new[] { a0, b1, a1 });
                    }
                }
                Lit(a, scene, mode, triangles, p => p, c => normal, wall, a.rhoWalls, normal);
            }
        }

        void ObjectFaces(Area a, Scene scene, ViewMode mode, Obstacle o)
        {
            var d = o.max - o.min;
            if (d.x <= 0 || d.y <= 0 || d.z <= 0) return;
            V3 x = new V3(d.x, 0, 0), y = new V3(0, d.y, 0), z = new V3(0, 0, d.z);
            var color = new Color(0.65f, 0.65f, 0.72f);
            Action<V3, V3, V3, V3> face = (origin, u, v, normal) =>
            {
                int nu = Math.Max(2, Math.Min(12, (int)Math.Ceiling(u.Length * 2))), nv = Math.Max(2, Math.Min(12, (int)Math.Ceiling(v.Length * 2)));
                var triangles = new List<V3[]>();
                for (int i = 0; i < nu; i++)
                    for (int j = 0; j < nv; j++)
                    {
                        V3 p = origin + u * ((double)i / nu) + v * ((double)j / nv), du = u * (1.0 / nu), dv = v * (1.0 / nv);
                        triangles.Add(new[] { p, p + du, p + du + dv });
                        triangles.Add(new[] { p, p + du + dv, p + dv });
                    }
                Lit(a, scene, mode, triangles, p => p, c => normal, color, 0.4, null);
            };
            face(o.min + z, x, y, new V3(0, 0, 1));
            face(o.min, x, z, new V3(0, -1, 0));
            face(o.min + y, x, z, new V3(0, 1, 0));
            face(o.min, y, z, new V3(-1, 0, 0));
            face(o.min + x, y, z, new V3(1, 0, 0));
        }

        /// <summary>Поверхность из треугольников; цвет каждой вершины - рассчитанная освещённость.</summary>
        void Lit(Area a, Scene scene, ViewMode mode, List<V3[]> triangles, Func<V3, V3> place, Func<V3, V3> normalAt,
                 Color albedo, double rho, V3? cullNormal)
        {
            var verts = new Vector3[triangles.Count * 3];
            var colors = new Color[verts.Length];
            var tris = new int[verts.Length];
            var cache = new Dictionary<string, Color>();
            double top = Math.Max(1, a.targetLux * 1.5);
            var middle = new Vector3();
            for (int t = 0; t < triangles.Count; t++)
            {
                var tri = triangles[t];
                var centre = (tri[0] + tri[1] + tri[2]) * (1.0 / 3);
                var normal = normalAt(centre);
                for (int k = 0; k < 3; k++)
                {
                    int i = t * 3 + k;
                    verts[i] = ToUnity(place(tri[k]));
                    tris[i] = i;
                    middle += verts[i];
                    var key = verts[i].x.ToString("0.000") + " " + verts[i].y.ToString("0.000") + " " + verts[i].z.ToString("0.000") + " " + normal.y.ToString("0.00");
                    Color color;
                    if (!cache.TryGetValue(key, out color))
                    {
                        // чуть внутрь от краёв, чтобы не считать точки прямо в углах
                        var p = place(tri[k] + (centre - tri[k]) * 0.02) + normal * 0.005;
                        double e = scene.Illuminance(p, normal);
                        if (mode == ViewMode.FalseColor)
                        {
                            double r, g, b;
                            Report.Color(e / top, out r, out g, out b);
                            color = new Color((float)r, (float)g, (float)b);
                        }
                        else
                        {
                            // яркость матовой поверхности ~ E*rho; экспозиция привязана к норме
                            float x = (float)Math.Pow(1 - Math.Exp(-2.2 * e * Math.Max(0.1, rho) / Math.Max(1, a.targetLux * 0.45)), 0.6);
                            color = new Color(albedo.r * x, albedo.g * x, albedo.b * x);
                        }
                        cache[key] = color;
                    }
                    colors[i] = color;
                }
            }
            if (verts.Length == 0) return;
            var go = Create(verts, colors, tris);
            if (cullNormal.HasValue) faces.Add(new Face { go = go, center = middle / verts.Length, inward = ToUnity(cullNormal.Value) });
        }

        /// <summary>Режим черчения: картинка плана, линии DXF, контур и поставленные точки.</summary>
        public void ShowPlan(Area a, List<V3> points)
        {
            Clear();
            var u = a.underlay;
            if (u.image.Length > 0)
            {
                if (planSource != u.image)
                {
                    planSource = u.image;
                    if (planTexture != null) Destroy(planTexture);
                    planTexture = new Texture2D(2, 2);
                    planTexture.LoadImage(Convert.FromBase64String(u.image));
                }
                if (planMaterial == null) planMaterial = new Material(Resources.Load<Shader>("Underlay"));
                planMaterial.mainTexture = planTexture;
                double w = u.pixelWidth * u.metersPerPixel, h = u.pixelHeight * u.metersPerPixel;
                var o = u.offset;
                var mesh = new Mesh
                {
                    vertices = new[] { ToUnity(o), ToUnity(o + new V3(w, 0, 0)), ToUnity(o + new V3(w, h, 0)), ToUnity(o + new V3(0, h, 0)) },
                    uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
                    triangles = new[] { 0, 2, 1, 0, 3, 2 }
                };
                mesh.RecalculateBounds();
                var go = new GameObject("Plan");
                go.transform.SetParent(root, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = planMaterial;
            }
            float unit = (float)(2 * Math.Tan(cam.fieldOfView * Math.PI / 360) * distance / Screen.height) * 2; // ~2 пикселя
            var lift = new Vector3(0, unit, 0);
            for (int i = 0; i + 1 < u.lines.Count && i < 8000; i += 2)
                Line(ToUnity(u.lines[i]) + lift, ToUnity(u.lines[i + 1]) + lift, unit, new Color(0.7f, 0.8f, 0.9f));
            var outline = Geometry.Outline(a);
            for (int i = 0; i < outline.Count; i++)
                Line(ToUnity(outline[i]) + lift * 2, ToUnity(outline[(i + 1) % outline.Count]) + lift * 2, unit, new Color(1f, 0.75f, 0.1f));
            for (int i = 0; i < points.Count; i++)
            {
                Box(ToUnity(points[i]) + lift * 3, new Vector3(unit * 4, unit, unit * 4), Quaternion.identity, Color.magenta);
                if (i > 0) Line(ToUnity(points[i - 1]) + lift * 3, ToUnity(points[i]) + lift * 3, unit, Color.magenta);
            }
        }

        public void FocusPlan(Area a)
        {
            double w = a.length, h = a.width;
            var u = a.underlay;
            var centre = new V3(a.length / 2, a.width / 2, 0);
            if (u.image.Length > 0)
            {
                w = u.pixelWidth * u.metersPerPixel; h = u.pixelHeight * u.metersPerPixel;
                centre = u.offset + new V3(w / 2, h / 2, 0);
            }
            target = ToUnity(centre);
            distance = (float)(Math.Max(w, h) * 1.4);
            TopView();
        }

        /// <summary>Сколько метров в одном пикселе экрана (для привязки точек).</summary>
        public double MetersPerPixel { get { return 2 * Math.Tan(cam.fieldOfView * Math.PI / 360) * distance / Screen.height; } }

        GameObject Create(Vector3[] verts, Color[] colors, int[] tris)
        {
            var mesh = new Mesh { vertices = verts, colors = colors, triangles = tris };
            mesh.RecalculateBounds();
            var go = new GameObject("Mesh");
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        void Box(Vector3 center, Vector3 size, Quaternion rotation, Color color)
        {
            var verts = new Vector3[8];
            var colors = new Color[8];
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? -0.5f : 0.5f, (i & 4) == 0 ? -0.5f : 0.5f);
                verts[i] = center + rotation * Vector3.Scale(c, size);
                colors[i] = color * ((i & 2) == 0 ? 1f : 0.65f);
                colors[i].a = 1;
            }
            int[] t = { 0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3 };
            Create(verts, colors, t);
        }

        void Line(Vector3 a, Vector3 b, float thickness, Color color)
        {
            var d = b - a;
            if (d.magnitude < 0.001f) return;
            Box((a + b) / 2, new Vector3(thickness, d.magnitude, thickness), Quaternion.FromToRotation(Vector3.up, d.normalized), color);
        }

        /// <summary>Точка пола под курсором в координатах расчёта.</summary>
        public bool FloorPoint(out V3 point)
        {
            point = new V3();
            var ray = cam.ScreenPointToRay(Input.mousePosition);
            if (ray.direction.y >= -0.001f) return false;
            var p = ray.origin - ray.direction * (ray.origin.y / ray.direction.y);
            point = new V3(p.x, p.z, 0);
            return true;
        }

        void LateUpdate()
        {
            float left = Mathf.Clamp01(panelWidth / Screen.width);
            cam.rect = new Rect(left, 0, 1 - left, 1);
            var mouse = Input.mousePosition;
            bool over = mouse.x > panelWidth;
            var delta = mouse - lastMouse;
            lastMouse = mouse;
            if (over)
            {
                distance *= 1 - Mathf.Clamp(Input.mouseScrollDelta.y, -3, 3) * 0.08f;
                distance = Mathf.Clamp(distance, 1, 1500);
                if (planMode) { yaw = 0; pitch = 89.9f; }
                if (planMode && Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0) && delta.sqrMagnitude > 4)
                    target -= (cam.transform.right * delta.x + cam.transform.up * delta.y) * (float)MetersPerPixel;
                if (!planMode && Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0))
                {
                    yaw += delta.x * 0.3f;
                    pitch = Mathf.Clamp(pitch - delta.y * 0.3f, 3, 89.9f);
                }
                if (Input.GetMouseButton(1) && !Input.GetMouseButtonDown(1))
                    target -= (cam.transform.right * delta.x + cam.transform.up * delta.y) * (distance * 0.0012f);
            }
            var q = Quaternion.Euler(pitch, yaw, 0);
            cam.transform.position = target - q * Vector3.forward * distance;
            cam.transform.rotation = q;

            // прячем стены, смотрящие на камеру снаружи
            foreach (var f in faces) f.go.SetActive(Vector3.Dot(cam.transform.position - f.center, f.inward) > 0);
        }
    }
}
