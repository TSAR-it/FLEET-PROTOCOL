using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace FleetProtocol.Editor
{
    public static class WebGLBuild
    {
        public static void Run()
        {
            string[] scenes = EditorBuildSettings
                .scenes.Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();

            if (scenes.Length == 0)
                throw new BuildFailedException(
                    "Enable at least one scene in Unity Build Profiles."
                );

            string[] args = Environment.GetCommandLineArgs();
            int outputArg = Array.IndexOf(args, "-customBuildPath");
            if (
                outputArg >= 0
                && (
                    outputArg + 1 == args.Length
                    || args[outputArg + 1].StartsWith("-", StringComparison.Ordinal)
                )
            )
                throw new BuildFailedException("-customBuildPath requires an output directory.");

            string outputPath = Path.GetFullPath(
                outputArg < 0 ? "Build/WebGL/FleetProtocol" : args[outputArg + 1]
            );

            Directory.CreateDirectory(outputPath);

            bool previousFallback = PlayerSettings.WebGL.decompressionFallback;
            var previousCompression = PlayerSettings.WebGL.compressionFormat;
            try
            {
                // GitHub Pages cannot set Unity's required Content-Encoding headers.
                PlayerSettings.WebGL.decompressionFallback = true;
                if (Array.IndexOf(args, "-fleetPreview") >= 0)
                    PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Gzip;

                BuildReport report = BuildPipeline.BuildPlayer(
                    new BuildPlayerOptions
                    {
                        scenes = scenes,
                        locationPathName = outputPath,
                        target = BuildTarget.WebGL,
                        options = BuildOptions.StrictMode,
                    }
                );

                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException(
                        $"WebGL build ended with {report.summary.result}."
                    );

                if (!File.Exists(Path.Combine(outputPath, "index.html")))
                    throw new BuildFailedException(
                        $"WebGL build did not create an index.html in {outputPath}."
                    );
            }
            finally
            {
                PlayerSettings.WebGL.decompressionFallback = previousFallback;
                PlayerSettings.WebGL.compressionFormat = previousCompression;
            }
        }
    }
}
