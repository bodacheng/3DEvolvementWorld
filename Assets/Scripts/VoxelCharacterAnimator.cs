using UnityEngine;

public sealed class VoxelCharacterAnimator : MonoBehaviour
{
    private Transform trackedRoot;
    private Transform torso;
    private Transform headPivot;
    private Transform leftArmPivot;
    private Transform rightArmPivot;
    private Transform leftLegPivot;
    private Transform rightLegPivot;
    private Transform capePivot;
    private Vector3 lastTrackedPosition;
    private float gaitPhase;
    private bool isInitialized;

    public void Configure(
        Transform trackedRootTransform,
        Transform torsoTransform,
        Transform headTransform,
        Transform leftArmTransform,
        Transform rightArmTransform,
        Transform leftLegTransform,
        Transform rightLegTransform,
        Transform capeTransform)
    {
        trackedRoot = trackedRootTransform;
        torso = torsoTransform;
        headPivot = headTransform;
        leftArmPivot = leftArmTransform;
        rightArmPivot = rightArmTransform;
        leftLegPivot = leftLegTransform;
        rightLegPivot = rightLegTransform;
        capePivot = capeTransform;
        lastTrackedPosition = trackedRoot != null ? trackedRoot.position : Vector3.zero;
        isInitialized = trackedRoot != null;
    }

    private void LateUpdate()
    {
        if (!isInitialized || trackedRoot == null)
        {
            return;
        }

        float deltaTime = Mathf.Max(0.0001f, Time.deltaTime);
        Vector3 velocity = (trackedRoot.position - lastTrackedPosition) / deltaTime;
        lastTrackedPosition = trackedRoot.position;

        float moveSpeed = Vector3.ProjectOnPlane(velocity, Vector3.up).magnitude;
        float moveBlend = Mathf.Clamp01(moveSpeed / 5.4f);
        gaitPhase += deltaTime * Mathf.Lerp(1.6f, 9f, moveBlend);

        float limbSwing = Mathf.Sin(gaitPhase) * 34f * moveBlend;
        float counterSwing = Mathf.Sin(gaitPhase + Mathf.PI) * 34f * moveBlend;
        float verticalTilt = Mathf.Clamp(-velocity.y * 7f, -14f, 18f);
        float bodyBob = Mathf.Abs(Mathf.Sin(gaitPhase * 0.5f)) * 0.03f * moveBlend;

        if (torso != null)
        {
            torso.localPosition = new Vector3(0f, 1.02f + bodyBob, 0f);
            torso.localRotation = Quaternion.Euler(verticalTilt * 0.2f, 0f, Mathf.Sin(gaitPhase * 0.5f) * 2.5f * moveBlend);
        }

        if (headPivot != null)
        {
            headPivot.localRotation = Quaternion.Euler(verticalTilt * 0.32f - 2f + Mathf.Sin(gaitPhase * 0.25f) * 2.2f, 0f, 0f);
        }

        if (leftArmPivot != null)
        {
            leftArmPivot.localRotation = Quaternion.Euler(counterSwing, 0f, 0f);
        }

        if (rightArmPivot != null)
        {
            rightArmPivot.localRotation = Quaternion.Euler(limbSwing, 0f, 0f);
        }

        if (leftLegPivot != null)
        {
            leftLegPivot.localRotation = Quaternion.Euler(limbSwing, 0f, 0f);
        }

        if (rightLegPivot != null)
        {
            rightLegPivot.localRotation = Quaternion.Euler(counterSwing, 0f, 0f);
        }

        if (capePivot != null)
        {
            float capeLift = 16f + moveBlend * 14f + Mathf.Max(0f, -velocity.y) * 1.8f;
            capePivot.localRotation = Quaternion.Euler(capeLift, 0f, 0f);
        }
    }
}
