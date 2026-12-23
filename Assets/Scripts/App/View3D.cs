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
            cam.farClipPlane = 2000;
            material = new Material(Resources.Load<Shader>("VertexColor"));
        }

        public void Focus(Area a)
        {
            target = ToUnity(new V3(a.length / 2, a.width / 2, 0));
            double size = Math.Max(a.length, a.width) + (a.layout == Layout.Masts ? 2 * a.mastOffset : 0);
            distance = (float)Math.Max(size * 1.4, a.height * 2.5);
            yaw = 20; pitch = 50;
        }

        public void TopView() { yaw = 0; pitch = 89.9f; }

        public void Show(Area a, Scene scene, ViewMode mode, int selected)
        {
            if (root != null)
            {
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true)) Destroy(mf.sharedMesh);
                Destroy(root.gameObject);
            }
            faces.Clear();
            root = new GameObject("Area").transform;
            double L = a.length, W = a.width, H = a.height;
            bool outdoor = a.kind == AreaKind.Outdoor;

            Color floor = outdoor ? new Color(0.35f, 0.75f, 0.3f) : new Color(0.85f, 0.7f, 0.5f);
            Surface(a, scene, mode, new V3(0, 0, 0), new V3(L, 0, 0), new V3(0, W, 0), new V3(0, 0, 1), floor, a.rhoFloor, 90, false);
            if (!outdoor)
            {
                var wall = new Color(0.95f, 0.94f, 0.9f);
                Surface(a, scene, mode, new V3(0, 0, H), new V3(L, 0, 0), new V3(0, W, 0), new V3(0, 0, -1), Color.white, a.rhoCeiling, 30, true);
                Surface(a, scene, mode, new V3(0, 0, 0), new V3(L, 0, 0), new V3(0, 0, H), new V3(0, 1, 0), wall, a.rhoWalls, 40, true);
                Surface(a, scene, mode, new V3(0, W, 0), new V3(L, 0, 0), new V3(0, 0, H), new V3(0, -1, 0), wall, a.rhoWalls, 40, true);
                Surface(a, scene, mode, new V3(0, 0, 0), new V3(0, W, 0), new V3(0, 0, H), new V3(1, 0, 0), wall, a.rhoWalls, 40, true);
                Surface(a, scene, mode, new V3(L, 0, 0), new V3(0, W, 0), new V3(0, 0, H), new V3(-1, 0, 0), wall, a.rhoWalls, 40, true);
            }

            foreach (var o in a.obstacles)
            {
                var min = ToUnity(o.min); var max = ToUnity(o.max);
                Box((min + max) / 2, max - min, Quaternion.identity, new Color(0.45f, 0.45f, 0.5f));
            }

            float unit = (float)Math.Max(0.12, Math.Max(L, W) / 120);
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

        void Surface(Area a, Scene scene, ViewMode mode, V3 origin, V3 u, V3 v, V3 normal, Color albedo, double rho, int detail, bool cull)
        {
            double step = Math.Max(u.Length, v.Length) / detail;
            int nu = Math.Max(2, (int)Math.Ceiling(u.Length / step));
            int nv = Math.Max(2, (int)Math.Ceiling(v.Length / step));
            var verts = new Vector3[(nu + 1) * (nv + 1)];
            var colors = new Color[verts.Length];
            var tris = new int[nu * nv * 6];
            double top = Math.Max(1, a.targetLux * 1.5);
            for (int i = 0; i <= nu; i++)
                for (int j = 0; j <= nv; j++)
                {
                    int k = i * (nv + 1) + j;
                    // чуть внутрь от краёв, чтобы не считать точки прямо в углах
                    double s = Math.Max(0.002, Math.Min(0.998, (double)i / nu)), t = Math.Max(0.002, Math.Min(0.998, (double)j / nv));
                    var p = origin + u * s + v * t + normal * 0.005;
                    verts[k] = ToUnity(origin + u * ((double)i / nu) + v * ((double)j / nv));
                    double e = scene.Illuminance(p, normal);
                    if (mode == ViewMode.FalseColor)
                    {
                        double r, g, b;
                        Report.Color(e / top, out r, out g, out b);
                        colors[k] = new Color((float)r, (float)g, (float)b);
                    }
                    else
                    {
                        // яркость матовой поверхности ~ E*rho; экспозиция привязана к норме
                        float x = (float)Math.Pow(1 - Math.Exp(-2.2 * e * Math.Max(0.1, rho) / Math.Max(1, a.targetLux * 0.45)), 0.6);
                        colors[k] = new Color(albedo.r * x, albedo.g * x, albedo.b * x);
                    }
                    if (i < nu && j < nv)
                    {
                        int q = (i * nv + j) * 6;
                        tris[q] = k; tris[q + 1] = k + 1; tris[q + 2] = k + nv + 2;
                        tris[q + 3] = k; tris[q + 4] = k + nv + 2; tris[q + 5] = k + nv + 1;
                    }
                }
            var go = Create(verts, colors, tris);
            if (cull) faces.Add(new Face { go = go, center = ToUnity(origin + u * 0.5 + v * 0.5), inward = ToUnity(normal) });
        }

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
                distance = Mathf.Clamp(distance, 1, 600);
                if (Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0))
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
