using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using OpenWorldCar.World;

namespace OpenWorldCar.EditorTools
{
    /// <summary>
    /// 1-click Editor menu items and Inspector quick-buttons for switching Time of Day presets.
    /// </summary>
    public static class TimeOfDayMenu
    {
        const string RootMenu = "Tools/OpenWorldCar/Time of Day/";

        [MenuItem(RootMenu + "Morning", false, 1)]     static void SetMorning()    => Apply(TimeOfDayPreset.Morning);
        [MenuItem(RootMenu + "Noon", false, 2)]        static void SetNoon()       => Apply(TimeOfDayPreset.Noon);
        [MenuItem(RootMenu + "Golden Hour", false, 3)] static void SetGoldenHour() => Apply(TimeOfDayPreset.GoldenHour);
        [MenuItem(RootMenu + "Evening", false, 4)]     static void SetEvening()    => Apply(TimeOfDayPreset.Evening);
        [MenuItem(RootMenu + "Night", false, 5)]       static void SetNight()      => Apply(TimeOfDayPreset.Night);

        [MenuItem(RootMenu + "Morning", true)]
        [MenuItem(RootMenu + "Noon", true)]
        [MenuItem(RootMenu + "Golden Hour", true)]
        [MenuItem(RootMenu + "Evening", true)]
        [MenuItem(RootMenu + "Night", true)]
        static bool Validate() => FindController() != null;

        public static TimeOfDayController FindController() =>
            Object.FindAnyObjectByType<TimeOfDayController>();

        public static void Apply(TimeOfDayPreset preset)
        {
            var ctrl = FindController();
            if (ctrl == null)
            {
                EditorUtility.DisplayDialog("Time of Day",
                    "No TimeOfDayController found in the open scene.", "OK");
                return;
            }
            Undo.RecordObject(ctrl, $"Set Time of Day: {preset}");
            ctrl.SetPreset(preset, instant: true);
            EditorUtility.SetDirty(ctrl);
            if (!Application.isPlaying)
                EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
            SceneView.RepaintAll();
            Debug.Log($"[TimeOfDayMenu] Applied preset: {preset}", ctrl);
        }
    }

    [CustomEditor(typeof(TimeOfDayController))]
    public sealed class TimeOfDayControllerEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            var ctrl = (TimeOfDayController)target;

            EditorGUILayout.LabelField("Quick Time of Day Switcher", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            DrawPresetButton(ctrl, TimeOfDayPreset.Morning, "Morning");
            DrawPresetButton(ctrl, TimeOfDayPreset.Noon, "Noon");
            DrawPresetButton(ctrl, TimeOfDayPreset.GoldenHour, "Golden");
            DrawPresetButton(ctrl, TimeOfDayPreset.Evening, "Evening");
            DrawPresetButton(ctrl, TimeOfDayPreset.Night, "Night");
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space(6);
            DrawDefaultInspector();
        }

        private static void DrawPresetButton(TimeOfDayController ctrl, TimeOfDayPreset preset, string label)
        {
            var prevBg = GUI.backgroundColor;
            if (ctrl.ActivePreset == preset)
                GUI.backgroundColor = new Color(0.55f, 0.85f, 1.0f, 1f);

            if (GUILayout.Button(label, GUILayout.Height(24)))
            {
                Undo.RecordObject(ctrl, $"Set Time of Day: {preset}");
                ctrl.SetPreset(preset, instant: !Application.isPlaying);
                EditorUtility.SetDirty(ctrl);
                if (!Application.isPlaying)
                    EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
                SceneView.RepaintAll();
            }
            GUI.backgroundColor = prevBg;
        }
    }
}
