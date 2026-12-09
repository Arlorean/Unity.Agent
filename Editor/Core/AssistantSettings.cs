using System;
using System.IO;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// Team-shared settings, stored in ProjectSettings/UnityAgent.json (committed with the project).
    /// </summary>
    [Serializable]
    public class AssistantSettings
    {
        [Tooltip("Maximum agent turns per question. 0 means no limit.")]
        public int maxTurns = 40;

        [Tooltip("Show the Do it mode (lets the assistant change files).")]
        public bool offerDoItMode = true;

        [Tooltip("The workspace's monthly spend limit in US dollars, for the budget bar. 0 hides it.")]
        public float monthlyBudgetUsd = 0;

        [Tooltip("Day of the month the budget renews (1-28).")]
        public int budgetRenewDay = 1;

        static AssistantSettings s_Instance;
        static DateTime s_LoadedStamp;

        public static AssistantSettings Instance
        {
            get
            {
                var path = AssistantPaths.ProjectSettingsFile;
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                if (s_Instance == null || stamp != s_LoadedStamp)
                {
                    s_Instance = Load(path);
                    s_LoadedStamp = stamp;
                }
                return s_Instance;
            }
        }

        static AssistantSettings Load(string path)
        {
            var s = new AssistantSettings();
            try
            {
                if (File.Exists(path)) JsonUtility.FromJsonOverwrite(File.ReadAllText(path), s);
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Couldn't read " + path + ": " + ex.Message);
            }
            return s;
        }

        public void Save()
        {
            var path = AssistantPaths.ProjectSettingsFile;
            File.WriteAllText(path, JsonUtility.ToJson(this, true));
            s_LoadedStamp = File.GetLastWriteTimeUtc(path);
            s_Instance = this;
        }
    }
}
