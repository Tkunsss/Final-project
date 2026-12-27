using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;

public static class GameManagerSetupTool
{
    private const string ScenePath = "Assets/Scenes/PhnomPenhDriving.unity";

    [MenuItem("Tools/Phnom Penh/Setup Minimum Playable Demo")]
    private static void SetupMenu()
    {
        SetupActiveDemo();
    }

    private static void SetupActiveDemo()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded || scene.path != ScenePath)
        {
            EditorUtility.DisplayDialog(
                "Demo setup failed",
                "Open Assets/Scenes/PhnomPenhDriving.unity before setup.",
                "OK");
            return;
        }

        if (Object.FindFirstObjectByType<GameManager>() != null)
        {
            EditorUtility.DisplayDialog(
                "Demo setup",
                "The GameManager is already present.",
                "OK");
            return;
        }

        VehicleController vehicle = Object.FindFirstObjectByType<VehicleController>();
        VehicleInput input = Object.FindFirstObjectByType<VehicleInput>();
        RoadVehicleDetector detector = Object.FindFirstObjectByType<RoadVehicleDetector>();
        PauseMenu pauseMenu = Object.FindFirstObjectByType<PauseMenu>();

        if (vehicle == null || input == null || detector == null)
        {
            EditorUtility.DisplayDialog(
                "Demo setup failed",
                "The existing vehicle, input, or road detector could not be found.",
                "OK");
            return;
        }

        if (Object.FindFirstObjectByType<EventSystem>() == null)
        {
            GameObject eventSystem = new GameObject("EventSystem");
            Undo.RegisterCreatedObjectUndo(eventSystem, "Create demo event system");
            eventSystem.AddComponent<EventSystem>();
            eventSystem.AddComponent<InputSystemUIInputModule>();
        }

        GameObject managerObject = new GameObject("GameManager");
        Undo.RegisterCreatedObjectUndo(managerObject, "Create minimum playable demo GameManager");
        managerObject.AddComponent<GameManager>();

        if (pauseMenu != null)
            pauseMenu.SetPaused(false);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        SceneView.RepaintAll();

        Debug.Log(
            "Minimum playable demo GameManager setup complete. " +
            "Use Start Game in Play Mode. Existing vehicle, camera, road network, and Level 1 signs are preserved.");
    }
}
