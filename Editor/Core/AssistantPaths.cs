using System;
using System.IO;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>All well-known paths used by the package, in one place.</summary>
    public static class AssistantPaths
    {
        public const string PackageName = "com.arlorean.unity-agent";
        public const string DisplayName = "Unity Agent";
        public const string SupportContact = "Adam";
        public const string MenuRoot = "Tools/" + DisplayName + "/";

        static string s_ProjectRoot;

        /// <summary>The Unity project folder (parent of Assets). Cached so it can be read from background threads.</summary>
        public static string ProjectRoot
        {
            get
            {
                if (s_ProjectRoot == null)
                    s_ProjectRoot = Directory.GetParent(Application.dataPath).FullName;
                return s_ProjectRoot;
            }
        }

        /// <summary>Call once from the main thread so background threads can use <see cref="ProjectRoot"/>.</summary>
        public static void WarmUp()
        {
            _ = ProjectRoot;
            _ = PackageRoot;
        }

        public static string DataRoot => Path.Combine(ProjectRoot, "Library", "AIAssistant");
        public static string RunsDir => Path.Combine(DataRoot, "runs");
        public static string LogsDir => Path.Combine(DataRoot, "logs");
        public static string ActiveRunFile => Path.Combine(DataRoot, "active-run.json");
        public static string ConversationFile => Path.Combine(DataRoot, "conversation.json");

        public static string UserProfile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        /// <summary>Where the Claude Code native installer puts claude.exe.</summary>
        public static string ClaudeNativeExe => Path.Combine(UserProfile, ".local", "bin", "claude.exe");

        /// <summary>Install home we use for the Unity CLI when we install it ourselves (UNITY_CLI_HOME).</summary>
        public static string OurUnityCliHome => Path.Combine(LocalAppData, "UnityAgent", "unity-cli");
        public static string OurUnityCliExe => Path.Combine(OurUnityCliHome, "bin", "unity.exe");

        /// <summary>Default location used by the Unity CLI installer when UNITY_CLI_HOME is not set.</summary>
        public static string DefaultUnityCliExe => Path.Combine(LocalAppData, "Unity", "bin", "unity.exe");

        static string s_PackageRoot;

        /// <summary>Absolute path of this package's folder (works for git, local and embedded packages).</summary>
        public static string PackageRoot
        {
            get
            {
                if (s_PackageRoot == null)
                {
                    var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AssistantPaths).Assembly);
                    s_PackageRoot = info != null ? info.resolvedPath : Path.GetFullPath(Path.Combine("Packages", PackageName));
                }
                return s_PackageRoot;
            }
        }

        public static string TemplatesDir => Path.Combine(PackageRoot, "Templates~");
        public static string ProjectSettingsFile => Path.Combine(ProjectRoot, "ProjectSettings", "UnityAgent.json");

        public static void EnsureDir(string dir)
        {
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }
    }
}
