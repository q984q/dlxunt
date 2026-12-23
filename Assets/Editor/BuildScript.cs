using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildScript
{
    const string ScenePath = "Assets/Main.unity";

    [MenuItem("LightCalc/Собрать для браузера")]
    public static void BuildWeb()
    {
        // приложение создаёт всё само, поэтому достаточно пустой сцены
        if (!File.Exists(ScenePath))
            EditorSceneManager.SaveScene(EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single), ScenePath);

        PlayerSettings.productName = "LightCalc";
        // без сжатия: работает на любом хостинге без настройки заголовков
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;

        // game-ci передаёт путь через -customBuildPath
        var output = "Build/Web";
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "-customBuildPath") output = args[i + 1];

        var report = BuildPipeline.BuildPlayer(new[] { ScenePath }, output, BuildTarget.WebGL, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
        {
            Debug.LogError("Сборка не удалась");
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
