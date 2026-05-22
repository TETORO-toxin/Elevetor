using UdonSharp;
using UnityEngine;

public class ElevatorFloor : UdonSharpBehaviour
{
    [Tooltip("このFloorの階番号(0..31)。")]
    public int floorIndex = 0;

    [Tooltip("停止位置として使うTransform。未設定ならこのGameObjectのTransformを使用。")]
    public Transform stopPoint;

    public float GetStopY()
    {
        Transform t = stopPoint != null ? stopPoint : transform;
        return t.position.y;
    }
}