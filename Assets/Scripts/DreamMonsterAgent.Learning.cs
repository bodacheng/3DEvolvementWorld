using UnityEngine;

public sealed partial class DreamMonsterAgent
{
    private bool learningEnabled = true, learningIntervalActive;
    private float learningIntervalTime, learningReward, sightRewardCooldown, pendingSightReward, lastAppendageRewardRate;
    private DreamLearningObservation intervalObservation;
    private DreamMonsterBehavior intervalBehavior;
    private int intervalMotionSignature;
    private bool hasRememberedObserver, observerWasVisible, hasObserverBaseline;
    private Vector3 rememberedObserver, observedVelocity, previousObservedPosition;
    private float rememberedObserverAge, observedPlayerSpeed, observedPlayerApproach;

    public bool LearningEnabled
    {
        get => learningEnabled;
        set {
            if (learningEnabled == value) return;
            learningEnabled = value;
            DiscardLearningInterval();
        }
    }

    public DreamLearningObservation LatestLearningObservation { get; private set; }
    public int LearningTransitions => library?.learning?.transitions ?? 0;
    public int RewardedLearningTransitions => library?.learning?.rewardedTransitions ?? 0;

    // The navigator may search a recent sighting, but cannot query the player's
    // hidden current position. Velocity is learned only from consecutive sightings.
    public bool TryGetRememberedObserver(out Vector3 position, out Vector3 velocity, out float age)
    {
        position = rememberedObserver; velocity = observedVelocity; age = rememberedObserverAge;
        return hasRememberedObserver && age <= 8f;
    }

    private void UpdateLearningPerception(float dt, Vector3 observer, bool visible, bool hasWaypoint)
    {
        sightRewardCooldown = Mathf.Max(0f, sightRewardCooldown - dt);
        if (visible) {
            Vector3 displacement = observer - previousObservedPosition; displacement.y = 0f;
            bool continuous = hasObserverBaseline && observerWasVisible;
            // A reset/teleport is not evidence about player speed or action quality.
            if (continuous && displacement.magnitude > .25f + dt * 12f) {
                DiscardLearningInterval(); continuous = false;
            }
            Vector3 velocity = continuous ? displacement / dt : Vector3.zero;
            Vector3 towardObserver = observer - transform.position; towardObserver.y = 0f;
            float blend = 1f - Mathf.Exp(-dt * 5f);
            observedVelocity = continuous ? Vector3.Lerp(observedVelocity, velocity, blend) : Vector3.zero;
            observedPlayerSpeed = observedVelocity.magnitude;
            observedPlayerApproach = Vector3.Dot(-observedVelocity, towardObserver.normalized);
            if (!observerWasVisible && hasRememberedObserver && sightRewardCooldown <= 0f) {
                pendingSightReward = .15f; sightRewardCooldown = 12f;
            }
            rememberedObserver = observer; rememberedObserverAge = 0f; hasRememberedObserver = true;
            previousObservedPosition = observer; hasObserverBaseline = true;
        } else {
            rememberedObserverAge = Mathf.Min(30f, rememberedObserverAge + dt);
            hasObserverBaseline = false;
            observedPlayerSpeed = observedPlayerApproach = 0f;
        }
        observerWasVisible = visible;
        LatestLearningObservation = MakeLearningObservation(hasWaypoint, visible);
    }

    private DreamLearningObservation MakeLearningObservation(bool hasWaypoint, bool visible)
    {
        Vector3 delta = visible ? rememberedObserver - transform.position : Vector3.zero;
        delta.y = 0f;
        return new DreamLearningObservation {
            visible = visible, hasWaypoint = hasWaypoint, grounded = IsGrounded,
            // Unknown values are fixed sentinels, never leaked hidden-player coordinates.
            distance = visible ? delta.magnitude : 10f,
            bearing = visible ? Vector3.SignedAngle(transform.forward, delta, Vector3.up) / 180f : 0f,
            playerApproach = visible ? observedPlayerApproach : 0f,
            playerSpeed = visible ? observedPlayerSpeed : 0f,
            stuck = stuckTime, speed = Speed, phase = sensoryPhase
        };
    }

    private void BeginLearningInterval()
    {
        if (!learningEnabled || learningIntervalActive || action == null) return;
        intervalObservation = LatestLearningObservation;
        intervalBehavior = CurrentBehavior;
        intervalMotionSignature = DreamMotionEvolution.Signature(action);
        learningIntervalTime = learningReward = 0f;
        learningIntervalActive = true;
    }

    private void RecordLearningOutcome(float dt, Vector3 before, int previousCollisions,
        Vector3 waypoint, bool hasWaypoint, bool visible)
    {
        LatestLearningObservation = MakeLearningObservation(hasWaypoint, visible);
        lastAppendageRewardRate = 0f;
        if (!learningEnabled || !learningIntervalActive) { pendingSightReward = 0f; return; }
        Vector3 after = transform.position;
        float moved = Vector3.ProjectOnPlane(after - before, Vector3.up).magnitude;
        if (moved > DreamMotionEvolution.MaximumSpeed * dt + .08f) {
            DiscardLearningInterval(); return;
        }
        float reward = -.025f * dt; // No survival/standing-still reward.
        if (hasWaypoint && moved > .00001f) {
            Vector3 a = waypoint - before, b = waypoint - after; a.y = b.y = 0f;
            reward += Mathf.Clamp(a.magnitude - b.magnitude, -moved, moved) * .75f;
        }
        if (visible && moved > .00001f) {
            // Credit ONLY this monster's motion relative to the same observed
            // position, not the distance change caused by a moving player.
            float desiredDistance = observedPlayerApproach > .15f ? 4f : 2.8f;
            Vector3 a = rememberedObserver - before, b = rememberedObserver - after; a.y = b.y = 0f;
            float improvement = Mathf.Abs(a.magnitude - desiredDistance) - Mathf.Abs(b.magnitude - desiredDistance);
            reward += Mathf.Clamp(improvement, -moved, moved) * 1.8f;
            // Approaching into personal space is costly regardless of action label.
            if (b.magnitude < 1.5f && b.magnitude < a.magnitude) reward -= moved * 2f;
        }
        if (CollisionStops > previousCollisions) reward -= .6f * dt;
        if (hasWaypoint && DreamMotionEvolution.IsMovingBehavior(CurrentBehavior) && stuckTime > .2f)
            reward -= .3f * dt;
        if (!IsGrounded) reward -= .4f * dt;
        // Reacquiring sight counts only if the creature actually searched/moved;
        // toggling occlusion around a stationary observer cannot farm this bonus.
        if (pendingSightReward > 0f && moved > .00001f) reward += pendingSightReward;
        pendingSightReward = 0f;
        lastAppendageRewardRate = reward / Mathf.Max(.0001f, dt);
        learningReward += reward;
        learningIntervalTime += dt;
    }

    public void ReportNewRoomExplored()
    {
        if (learningEnabled && learningIntervalActive) learningReward += .35f;
    }

    private void CompleteLearningInterval(DreamLearningObservation after)
    {
        // Perception for this frame already ran. Keep any new reacquisition bonus
        // for this frame's movement, even when the previous interval ends here.
        float newlyObservedSightReward = pendingSightReward;
        if (learningEnabled && learningIntervalActive && learningIntervalTime >= .5f) {
            float actualReward = Mathf.Clamp(learningReward, -2f, 2f);
            DreamExperienceLearning.RecordTransition(library, intervalObservation, intervalBehavior,
                intervalMotionSignature, actualReward, after, learningIntervalTime);
            // The same measured progress/collision/player/environment outcome trains
            // local cell synapses. Appearance mutations do not grant a learning reward.
            cellNetwork.ApplyReward(actualReward, learningIntervalTime);
        }
        DiscardLearningInterval();
        pendingSightReward = newlyObservedSightReward;
    }

    private void DiscardLearningInterval()
    {
        learningIntervalActive = false;
        learningIntervalTime = learningReward = pendingSightReward = 0f;
    }

    private void ShiftLearningOrigin(Vector3 delta)
    {
        if (hasRememberedObserver) rememberedObserver -= delta;
        previousObservedPosition -= delta;
        hasObserverBaseline = false;
        DiscardLearningInterval();
    }
}
