using UnityEngine;
using UnityEngine.InputSystem;

public sealed class VoxelPlayerController : MonoBehaviour
{
    private const float WalkSpeed = 4.8f;
    private const float SprintSpeed = 7.1f;
    private const float Gravity = -22f;
    private const float FlightRiseSpeed = 3.4f;
    private const float FlightAcceleration = 8.5f;
    private const float ForcedJumpVelocity = 5.2f;
    private const float ForcedLiftSpeed = 4.2f;
    private const float ForcedLiftMinGain = 0.01f;
    private const float MaxFallSpeed = -11f;
    private const float LookSensitivity = 0.12f;
    private const float TurnSmoothTime = 0.08f;
    private const float CameraDistance = 4.8f;
    private const float CameraHeight = 1.55f;
    private const float CameraShoulderOffset = 0.45f;
    private const float CameraCollisionRadius = 0.18f;

    private EvolvingVoxelGame world;
    private CharacterController characterController;
    private Camera playerCamera;
    private Transform cameraPivot;
    private InputAction moveAction;
    private InputAction lookAction;
    private InputAction jumpAction;
    private InputAction rebuildAction;
    private InputAction resetAction;
    private InputAction sprintAction;
    private float cameraYaw;
    private float cameraPitch = 18f;
    private float verticalVelocity;
    private float turnVelocity;
    private bool inputEnabled = true;
    private bool isInitialized;
    private float WorldScale => world != null ? world.WorldUnitScale : 1f;

    public void Initialize(EvolvingVoxelGame owningWorld, Camera cameraComponent, CharacterController controller)
    {
        world = owningWorld;
        playerCamera = cameraComponent;
        characterController = controller;
        SetupInput();
        SetupCameraRig();
        LockCursor(true);
        isInitialized = true;
    }

    public void SetInputEnabled(bool shouldEnable)
    {
        inputEnabled = shouldEnable;
        LockCursor(shouldEnable);
        if (shouldEnable)
        {
            UpdateCamera(true);
        }
    }

    private void LateUpdate()
    {
        if (!isInitialized || characterController == null || playerCamera == null || !inputEnabled)
        {
            return;
        }

        HandleCursorState();
        HandleReset();
        HandleRebuild();
        HandleLook();
        HandleMovement();
        UpdateCamera();
    }

    private void OnDisable()
    {
        moveAction?.Disable();
        lookAction?.Disable();
        jumpAction?.Disable();
        rebuildAction?.Disable();
        resetAction?.Disable();
        sprintAction?.Disable();
    }

    private void OnDestroy()
    {
        moveAction?.Dispose();
        lookAction?.Dispose();
        jumpAction?.Dispose();
        rebuildAction?.Dispose();
        resetAction?.Dispose();
        sprintAction?.Dispose();
    }

    private void SetupInput()
    {
        moveAction = new InputAction("Move");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w")
            .With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a")
            .With("Right", "<Keyboard>/d");
        moveAction.Enable();

        lookAction = new InputAction("Look", binding: "<Mouse>/delta");
        lookAction.Enable();

        jumpAction = new InputAction("Jump", binding: "<Keyboard>/space");
        jumpAction.Enable();

        rebuildAction = new InputAction("Rebuild", binding: "<Keyboard>/n");
        rebuildAction.Enable();

        resetAction = new InputAction("Reset", binding: "<Keyboard>/r");
        resetAction.Enable();

        sprintAction = new InputAction("Sprint", binding: "<Keyboard>/leftShift");
        sprintAction.Enable();
    }

    private void SetupCameraRig()
    {
        cameraPivot = new GameObject("CameraPivot").transform;
        cameraPivot.SetParent(transform, false);
        cameraPivot.localPosition = new Vector3(0f, CameraHeight * WorldScale, 0f);

        playerCamera.transform.SetParent(null, true);
        cameraYaw = transform.eulerAngles.y;
        UpdateCamera(true);
    }

    private void HandleCursorState()
    {
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;

        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            LockCursor(false);
            return;
        }

        if (!world.CursorLocked && mouse != null && mouse.leftButton.wasPressedThisFrame)
        {
            LockCursor(true);
        }
    }

    private void HandleLook()
    {
        if (!world.CursorLocked)
        {
            return;
        }

        Vector2 lookDelta = lookAction.ReadValue<Vector2>() * LookSensitivity;
        cameraYaw += lookDelta.x;
        cameraPitch = Mathf.Clamp(cameraPitch - lookDelta.y, -20f, 58f);
    }

    private void HandleReset()
    {
        if (world == null || resetAction == null || !resetAction.WasPressedThisFrame())
        {
            return;
        }

        verticalVelocity = 0f;
        turnVelocity = 0f;
        world.ResetPlayerToSafeGround();
        UpdateCamera(true);
    }

    private void HandleRebuild()
    {
        if (world == null || rebuildAction == null || !rebuildAction.WasPressedThisFrame())
        {
            return;
        }

        verticalVelocity = 0f;
        turnVelocity = 0f;
        world.RebuildWorldFromScratch();
        UpdateCamera(true);
    }

    private void HandleMovement()
    {
        Vector2 moveInput = moveAction.ReadValue<Vector2>();
        Vector3 cameraForward = Vector3.ProjectOnPlane(playerCamera.transform.forward, Vector3.up).normalized;
        Vector3 cameraRight = Vector3.ProjectOnPlane(playerCamera.transform.right, Vector3.up).normalized;
        Vector3 moveDirection = (cameraForward * moveInput.y + cameraRight * moveInput.x);

        if (moveDirection.sqrMagnitude > 1f)
        {
            moveDirection.Normalize();
        }

        float worldScale = WorldScale;
        float speed = (sprintAction.IsPressed() ? SprintSpeed : WalkSpeed) * worldScale;
        bool isHoldingLift = jumpAction.IsPressed();
        float previousHeight = transform.position.y;

        if (characterController.isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = -2f * worldScale;
        }

        if (isHoldingLift)
        {
            float riseTarget = (sprintAction.IsPressed() ? FlightRiseSpeed * 1.18f : FlightRiseSpeed) * worldScale;
            if (characterController.isGrounded)
            {
                verticalVelocity = Mathf.Max(verticalVelocity, ForcedJumpVelocity * worldScale);
            }
            else
            {
                verticalVelocity = Mathf.MoveTowards(verticalVelocity, riseTarget, FlightAcceleration * worldScale * Time.deltaTime);
            }
        }
        else if (!characterController.isGrounded)
        {
            verticalVelocity = Mathf.Max(MaxFallSpeed * worldScale, verticalVelocity + Gravity * worldScale * Time.deltaTime);
        }

        Vector3 velocity = moveDirection * speed;
        velocity.y = verticalVelocity;
        CollisionFlags collisionFlags = characterController.Move(velocity * Time.deltaTime);

        if (isHoldingLift &&
            (collisionFlags & CollisionFlags.Above) == 0 &&
            transform.position.y - previousHeight < ForcedLiftMinGain * worldScale)
        {
            characterController.Move(Vector3.up * (ForcedLiftSpeed * worldScale * Time.deltaTime));
            verticalVelocity = Mathf.Max(verticalVelocity, FlightRiseSpeed * worldScale);
        }

        if (moveDirection.sqrMagnitude > 0.0001f)
        {
            float targetYaw = Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg;
            float smoothYaw = Mathf.SmoothDampAngle(transform.eulerAngles.y, targetYaw, ref turnVelocity, TurnSmoothTime);
            transform.rotation = Quaternion.Euler(0f, smoothYaw, 0f);
        }
    }

    private void UpdateCamera(bool snap = false)
    {
        if (cameraPivot == null)
        {
            return;
        }

        float worldScale = WorldScale;
        cameraPivot.position = transform.position + Vector3.up * (CameraHeight * worldScale);
        Quaternion lookRotation = Quaternion.Euler(cameraPitch, cameraYaw, 0f);
        Vector3 desiredOffset = lookRotation * new Vector3(CameraShoulderOffset * worldScale, 0.15f * worldScale, -CameraDistance * worldScale);
        Vector3 desiredPosition = cameraPivot.position + desiredOffset;
        Vector3 pivotToCamera = desiredPosition - cameraPivot.position;
        float desiredDistance = pivotToCamera.magnitude;
        Vector3 direction = desiredDistance > 0.001f ? pivotToCamera / desiredDistance : Vector3.back;

        if (Physics.SphereCast(
                cameraPivot.position,
                CameraCollisionRadius * worldScale,
                direction,
                out RaycastHit hit,
                desiredDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
        {
            desiredPosition = cameraPivot.position + direction * Mathf.Max(0.45f * worldScale, hit.distance - CameraCollisionRadius * worldScale);
        }

        if (snap)
        {
            playerCamera.transform.position = desiredPosition;
        }
        else
        {
            playerCamera.transform.position = Vector3.Lerp(playerCamera.transform.position, desiredPosition, 16f * Time.deltaTime);
        }

        Vector3 focusPoint = cameraPivot.position + Vector3.up * (0.15f * worldScale);
        playerCamera.transform.rotation = Quaternion.LookRotation(focusPoint - playerCamera.transform.position, Vector3.up);
    }

    private static void LockCursor(bool shouldLock)
    {
        Cursor.lockState = shouldLock ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !shouldLock;
    }
}
