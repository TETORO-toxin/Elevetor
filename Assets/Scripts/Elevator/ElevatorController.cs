using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ElevatorController : UdonSharpBehaviour
{
    [Header("References")]
    public Transform cabin;

    [Tooltip("各階の定義(Floorスクリプト)。インスペクターで並べても管理。")]
    public ElevatorFloor[] floors;

    [Tooltip("Animator(扉等)。パラメータ ElevetorF(int), ElevetorMoveing(bool), ElevetorDirection(int) を使います。")]
    public Animator animator;

    [Header("Movement")]
    public float speed = 2.0f;
    public float arriveThreshold = 0.01f;
    public float dwellSeconds = 1.0f;

    [Header("Authority")]
    public bool takeOwnershipOnRequest = true;

    [Header("Anti-float tweak")]
    [Tooltip("下降時に停止Yを少し上に補正して接地ズレを減らす(ワールドY)。0.01～0.05程度。")]
    public float downSnapUp = 0.02f;

    [UdonSynced] private int _currentFloor = 0;
    [UdonSynced] private int _targetFloor = 0;
    [UdonSynced] private bool _isMoving = false;
    [UdonSynced] private float _cabinY = 0f;
    [UdonSynced] private int _requestMask = 0;

    private float _dwellTimer = 0f;

    private const string PARAM_FLOOR = "ElevetorF";
    private const string PARAM_MOVING = "ElevetorMoveing";
    private const string PARAM_DIRECTION = "ElevetorDirection";

    private void Start()
    {
        if (cabin == null)
        {
            Debug.LogError("[ElevatorController] cabin is null.");
            enabled = false;
            return;
        }

        if (floors == null || floors.Length == 0)
        {
            Debug.LogError("[ElevatorController] floors is empty.");
            enabled = false;
            return;
        }

        ValidateFloorIndices();

        _currentFloor = Mathf.Clamp(_currentFloor, 0, 31);
        _targetFloor = Mathf.Clamp(_targetFloor, 0, 31);

        float y = GetFloorYOrFallback(_currentFloor);
        SetCabinY(y, true);

        ApplyAnimator();
    }

    public override void OnDeserialization()
    {
        _currentFloor = Mathf.Clamp(_currentFloor, 0, 31);
        _targetFloor = Mathf.Clamp(_targetFloor, 0, 31);

        SetCabinY(_cabinY, true);
        ApplyAnimator();
    }

    private void Update()
    {
        if (!Networking.IsOwner(gameObject))
        {
            SetCabinY(_cabinY, false);
            return;
        }

        if (_isMoving) TickMoving();
        else TickIdle();
    }

    private void TickMoving()
    {
        int tf = Mathf.Clamp(_targetFloor, 0, 31);
        float targetY = GetFloorYOrFallback(tf);

        bool goingDown = cabin.position.y > targetY;
        if (goingDown) targetY += downSnapUp;

        float currentY = cabin.position.y;
        float nextY = Mathf.MoveTowards(currentY, targetY, speed * Time.deltaTime);

        SetCabinY(nextY, true);
        _cabinY = cabin.position.y;

        if (Mathf.Abs(_cabinY - targetY) <= arriveThreshold)
        {
            _currentFloor = tf;
            _isMoving = false;
            _dwellTimer = dwellSeconds;

            ClearRequest(_currentFloor);

            ApplyAnimator();
            RequestSerialization();
            return;
        }

        ApplyAnimator();
        RequestSerialization();
    }

    private void TickIdle()
    {
        if (_dwellTimer > 0f)
        {
            _dwellTimer -= Time.deltaTime;
            if (_dwellTimer > 0f)
            {
                ApplyAnimator();
                return;
            }
            _dwellTimer = 0f;
        }

        int next = PickNextTargetByNearest(_currentFloor);
        if (next == -1)
        {
            _targetFloor = _currentFloor;
            _isMoving = false;
            ApplyAnimator();
            return;
        }

        if (next == _currentFloor)
        {
            ClearRequest(_currentFloor);
            ApplyAnimator();
            RequestSerialization();
            return;
        }

        _targetFloor = next;
        _isMoving = true;

        ApplyAnimator();
        RequestSerialization();
    }

    public void RequestFloor(int floorIndex)
    {
        if (floorIndex < 0 || floorIndex >= 32) return;

        VRCPlayerApi caller = Networking.LocalPlayer;
        if (takeOwnershipOnRequest && caller != null && !Networking.IsOwner(gameObject))
        {
            Networking.SetOwner(caller, gameObject);
        }

        SetRequest(floorIndex);

        ApplyAnimator();
        RequestSerialization();
    }

    private void ApplyAnimator()
    {
        if (animator == null) return;

        animator.SetInteger(PARAM_FLOOR, _currentFloor);
        animator.SetBool(PARAM_MOVING, _isMoving);
        animator.SetInteger(PARAM_DIRECTION, GetMoveDirection());
    }

    private int GetMoveDirection()
    {
        if (!_isMoving) return 0;
        if (_targetFloor > _currentFloor) return 1;
        if (_targetFloor < _currentFloor) return -1;
        return 0;
    }

    [Header("Remote Smoothing")]
    public float remoteFollowMultiplier = 1.2f;

    private void SetCabinY(float worldY, bool hardSet)
    {
        Vector3 p = cabin.position;

        if (hardSet)
        {
            p.y = worldY;
            cabin.position = p;
            return;
        }

        float dy = worldY - p.y;
        if (Mathf.Abs(dy) > 0.001f)
        {
            p.y = Mathf.MoveTowards(
                p.y,
                worldY,
                speed * remoteFollowMultiplier * Time.deltaTime
            );
            cabin.position = p;
        }
    }

    private float GetFloorYOrFallback(int floorIndex)
    {
        for (int i = 0; i < floors.Length; i++)
        {
            ElevatorFloor f = floors[i];
            if (f == null) continue;
            if (f.floorIndex != floorIndex) continue;
            return f.GetStopY();
        }

        Debug.LogWarning($"[ElevatorController] Floor index {floorIndex} not found in floors[]. Using floors[0].");
        return floors[0] != null ? floors[0].GetStopY() : cabin.position.y;
    }

    private void ValidateFloorIndices()
    {
        bool[] seen = new bool[32];
        for (int i = 0; i < floors.Length; i++)
        {
            if (floors[i] == null) continue;
            int idx = floors[i].floorIndex;
            if (idx < 0 || idx >= 32)
            {
                Debug.LogWarning($"[ElevatorController] floors[{i}] has out-of-range floorIndex={idx}. Valid: 0..31");
                continue;
            }
            if (seen[idx])
            {
                Debug.LogWarning($"[ElevatorController] Duplicate floorIndex={idx} in floors[].");
            }
            seen[idx] = true;
        }
    }

    private int PickNextTargetByNearest(int fromFloor)
    {
        if (_requestMask == 0) return -1;

        int best = -1;
        int bestDist = int.MaxValue;

        for (int f = 0; f < 32; f++)
        {
            if (!HasRequest(f)) continue;

            int dist = Mathf.Abs(f - fromFloor);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = f;
            }
            else if (dist == bestDist && best != -1)
            {
                if (f < best) best = f;
            }
        }

        return best;
    }

    private bool HasRequest(int floorIndex)
    {
        int bit = 1 << floorIndex;
        return (_requestMask & bit) != 0;
    }

    private void SetRequest(int floorIndex)
    {
        _requestMask |= (1 << floorIndex);
    }

    private void ClearRequest(int floorIndex)
    {
        _requestMask &= ~(1 << floorIndex);
    }

}