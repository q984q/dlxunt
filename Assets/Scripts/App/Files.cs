using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace LightCalc.App
{
    public static class Files
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void LC_OpenFile(string target, string method, string accept);
        [DllImport("__Internal")] static extern void LC_Download(string name, string text);
#endif

        /// <summary>Открывает файл и вызывает method(имя + "\n" + содержимое) у объекта target.</summary>
        public static void Open(GameObject target, string method, string accept)
        {
#if UNITY_EDITOR
            var path = UnityEditor.EditorUtility.OpenFilePanel("Открыть файл", "", "");
            if (string.IsNullOrEmpty(path)) return;
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            var content = ext == ".png" || ext == ".jpg" || ext == ".jpeg"
                ? System.Convert.ToBase64String(System.IO.File.ReadAllBytes(path))
                : System.IO.File.ReadAllText(path);
            target.SendMessage(method, System.IO.Path.GetFileName(path) + "\n" + content);
#elif UNITY_WEBGL
            LC_OpenFile(target.name, method, accept);
#endif
        }

        public static string Save(string name, string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            LC_Download(name, text);
            return "Файл скачан: " + name;
#else
            var path = System.IO.Path.Combine(Application.persistentDataPath, name);
            System.IO.File.WriteAllText(path, text);
            return "Сохранено: " + path;
#endif
        }
    }
}
