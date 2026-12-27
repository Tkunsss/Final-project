using UnityEngine;

public sealed class VehicleLevelSwitcher : MonoBehaviour
{
    [SerializeField] private VehicleInput vehicleInput;
    [SerializeField] private VehicleController vehicleController;
    [SerializeField] private RoadVehicleDetector roadDetector;
    [SerializeField] private RoadNetworkGraph level1Graph;
    [SerializeField] private RoadNetworkGraph level2Graph;
    [SerializeField] private Transform level1Spawn;
    [SerializeField] private Transform level2Spawn;

    public void Configure(
        VehicleInput input,
        VehicleController controller,
        RoadVehicleDetector detector,
        RoadNetworkGraph firstLevelGraph,
        RoadNetworkGraph secondLevelGraph,
        Transform firstLevelSpawn,
        Transform secondLevelSpawn)
    {
        vehicleInput = input;
        vehicleController = controller;
        roadDetector = detector;
        level1Graph = firstLevelGraph;
        level2Graph = secondLevelGraph;
        level1Spawn = firstLevelSpawn;
        level2Spawn = secondLevelSpawn;
    }

    public void SwitchLevel(RoadNetworkGraph graph, Transform spawnPoint)
    {
        if (roadDetector != null)
            roadDetector.SetNetwork(graph);
        if (vehicleController != null)
        {
            if (spawnPoint == null)
            {
                Transform fallback = GameObject.Find(
                    graph == level2Graph ? "VehicleSpawn_Level2" : "VehicleSpawn_Level1")?.transform;
                if (fallback != null)
                    spawnPoint = fallback;
            }
            if (spawnPoint == null)
                return;

            vehicleController.SetResetPoint(spawnPoint);
        }
    }
}
