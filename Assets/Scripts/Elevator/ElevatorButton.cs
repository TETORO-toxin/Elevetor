using UdonSharp;
using UnityEngine;

public class ElevatorButton : UdonSharpBehaviour
{
    public ElevatorController elevator;
    public int floorIndex = 0;

    public override void Interact()
    {
        if (elevator == null) return;
        elevator.RequestFloor(floorIndex);
    }
}