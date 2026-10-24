using System;
using System.Collections.Generic;
using UnityEngine;

// Kinematic capsule locomotion with contact-anchored procedural feet. The root is moved only
// by CharacterController.Move (except explicit world-origin rebasing). This is not a ragdoll
// or a learned physics simulator: proposals and live joints obey conservative local bounds.
public sealed partial class DreamMonsterAgent : MonoBehaviour
{
    private sealed class Leg
    {
        internal Transform upper, lower, foot;
        internal Vector3 hipLocal, restLocal, anchor, start, target;
        internal float phase;
        internal bool swinging, anchored;
    }

    private CharacterController controller;
    private Transform rig, torso, head, leftArm, rightArm, tail;
    private readonly List<Leg> legs = new List<Leg>();
    private Transform bodyDetails, headDetails;
    private Mesh generatedBodyMesh, generatedHeadMesh;
    private Texture2D generatedSurface;
    private int surfaceSignature, bodyPlanSignature;
    private Material bodyMaterial, accentMaterial, darkMaterial;
    private DreamCreatureMorphology morphology, displayed;
    private DreamMotionLibrary library;
    private DreamMotionGenome action;
    private System.Random random;
    private Vector3 planarVelocity;
    private float verticalVelocity, actionTime, behaviorTime, gaitPhase, turnVelocity;
    private float headYaw, headPitch, bodyLean, armSweep, crouch;
    private float headYawVelocity, headPitchVelocity, bodyLeanVelocity, armVelocity, crouchVelocity;
    private float stuckTime, previousSpeed, gaitBlend, neuralTime, sensoryPhase;
    private float evolutionPulseTime;
    public const float LearningObservationInterval = .75f;
    private const float EvolutionPulseDuration = 1.4f;
    private readonly float[] neuralSums = new float[DreamNeuralEvolution.MaximumNeurons];
    private DreamNeuralSenses neuralSenses;
    private bool initialized;
    private readonly RaycastHit[] sweepHits = new RaycastHit[16];

    public DreamMotionLibrary MotionLibrary => library;
    public DreamMonsterBehavior CurrentBehavior { get; private set; }
    public float CollisionRadius => .245f;
    public float CollisionHeight => .98f;
    public float RootRadius => CollisionRadius;
    public float RootHeight => CollisionHeight;
    public bool IsGrounded { get; private set; }
    public float Speed { get; private set; }
    public float FootSlip { get; private set; }
    public int CollisionStops { get; private set; }
    public int ControllerCollisionStops { get; private set; }
    public int SweepCollisionStops { get; private set; }
    public int AppliedMotionSignature => DreamMotionEvolution.Signature(action);
    public int ActiveFootContacts { get; private set; }
    public Vector3 Position => transform.position;
    public int SurfaceSignature => surfaceSignature;
    public Texture2D SurfaceTexture => generatedSurface;
    public int BodyPlanSignature => bodyPlanSignature;
    public int GeneratedDetailCount { get; private set; }
    public int NeuralSignature => DreamNeuralEvolution.Signature(library?.brain);
    public int NeuronCount => library?.brain?.neurons.Count ?? 0;
    public int SynapseCount => library?.brain?.synapses.Count ?? 0;
    public Vector4 NeuralMotorOutput => library?.brain == null ? Vector4.zero : new Vector4(
        DreamNeuralEvolution.Motor(library.brain, 0), DreamNeuralEvolution.Motor(library.brain, 1),
        DreamNeuralEvolution.Motor(library.brain, 2), DreamNeuralEvolution.Motor(library.brain, 3));
    public Vector4 AppliedMotorOutput => library?.brain == null ? Vector4.zero : new Vector4(
        MotorResponse(0), MotorResponse(1), MotorResponse(2), MotorResponse(3));
    public float EvolutionPulse => Mathf.Max(0f, Mathf.Sin(Mathf.PI * Mathf.Clamp01(evolutionPulseTime / EvolutionPulseDuration)));

    public void Initialize(DreamCreatureMorphology phenotype, DreamMotionLibrary motion, Vector3 spawn, int seed)
    {
        if (initialized) throw new InvalidOperationException("Dream monster is already initialized.");
        if (phenotype != null && phenotype.bodyPlan != null && (!DreamBodyPlanEvolution.IsValid(phenotype.bodyPlan) || phenotype.bodyPlan.kind != phenotype.kind))
            throw new ArgumentException("Unsafe dream creature structure.", nameof(phenotype));
        if (phenotype != null && phenotype.surface != null && !DreamSurfaceEvolution.IsValid(phenotype.surface))
            throw new ArgumentException("Unsafe dream creature material.", nameof(phenotype));
        morphology = DreamCreatureMorphology.Sanitize(phenotype);
        morphology.bodyPlan = morphology.bodyPlan ?? DreamBodyPlanEvolution.Create(morphology.kind, null, seed);
        morphology.surface = morphology.surface ?? DreamSurfaceEvolution.Create(null, seed, morphology.bodyColor, morphology.accentColor);
        displayed = DreamCreatureMorphology.Sanitize(morphology);
        library = DreamMotionEvolution.Clone(motion ?? DreamMotionEvolution.CreateDefault(seed));
        random = new System.Random(seed);
        gameObject.layer = 2; // Ignore Raycast; still collides with the environment and creatures.
        transform.position = spawn;
        transform.rotation = Quaternion.Euler(0f, Mathf.Repeat(seed * .153f, 360f), 0f);
        controller = gameObject.AddComponent<CharacterController>();
        controller.radius = CollisionRadius;
        controller.height = CollisionHeight;
        controller.center = Vector3.up * (CollisionHeight * .5f);
        controller.skinWidth = .012f;
        controller.stepOffset = .035f;
        controller.slopeLimit = 38f;
        controller.minMoveDistance = 0f;
        BuildRig();
        RefreshCreatedAppearance(morphology);
        ChooseAction(DreamMonsterBehavior.Listen);
        initialized = true;
        UpdateMorphology(1f);
        PoseRig(0f);
    }

    public DreamCreatureMorphology CaptureMorphology() => DreamCreatureMorphology.Sanitize(morphology);
    public DreamMotionLibrary CaptureMotionLibrary() => DreamMotionEvolution.Clone(library);

    public bool ApplyEvolution(DreamCreatureMorphology phenotype, DreamMotionLibrary motion)
    {
        if (!initialized || phenotype == null || motion == null) return false;
        // Reject an invalid proposal before sanitization can hide it as an absent old-save field.
        if (phenotype.bodyPlan != null && (!DreamBodyPlanEvolution.IsValid(phenotype.bodyPlan) || phenotype.bodyPlan.kind != phenotype.kind)) return false;
        if (phenotype.surface != null && !DreamSurfaceEvolution.IsValid(phenotype.surface)) return false;
        if (motion.brain != null && !DreamNeuralEvolution.IsValid(motion.brain)) return false;
        if (motion.learning != null && !DreamExperienceLearning.IsValid(motion.learning)) return false;
        DreamCreatureMorphology candidate = DreamCreatureMorphology.Sanitize(phenotype);
        candidate.bodyPlan = candidate.bodyPlan ?? DreamBodyPlanEvolution.Clone(morphology.bodyPlan);
        candidate.surface = candidate.surface ?? DreamSurfaceEvolution.Clone(morphology.surface);
        // Species topology stays stable for an existing individual; new lineages can have another rig.
        if (candidate.kind != morphology.kind) return false;
        if (motion.actions == null || motion.actions.Count < 7 || motion.actions.Count > DreamMotionEvolution.MaximumActions) return false;
        foreach (DreamMotionGenome candidateAction in motion.actions)
            if (!DreamMotionEvolution.IsValid(candidateAction)) return false;
        bool appearanceChanged = DreamSurfaceEvolution.Signature(candidate.surface) != surfaceSignature ||
            DreamBodyPlanEvolution.Signature(candidate.bodyPlan) != bodyPlanSignature;
        RefreshCreatedAppearance(candidate);
        if (appearanceChanged) evolutionPulseTime = EvolutionPulseDuration;
        morphology = candidate;
        library = DreamMotionEvolution.Clone(motion);
        DiscardLearningInterval();
        // The active pose finishes its transition. Newly accepted actions enter subsequent choices.
        behaviorTime = Mathf.Min(behaviorTime, .8f);
        return true;
    }

    public void Tick(float deltaTime, Vector3 waypoint, bool hasWaypoint, Vector3 observer, bool observerVisible)
    {
        if (!initialized || !controller.enabled || !gameObject.activeInHierarchy || deltaTime <= 0f) return;
        float dt = Mathf.Min(deltaTime, .05f); // bounded integration; stalls never create large physics steps.
        evolutionPulseTime = Mathf.Max(0f, evolutionPulseTime - dt);
        UpdateMorphology(Mathf.Min(1f, dt * 2.4f));
        behaviorTime -= dt;
        sensoryPhase = Mathf.Repeat(sensoryPhase + dt * .4f, Mathf.PI * 2f);
        UpdateLearningPerception(dt, observer, observerVisible, hasWaypoint);
        neuralSenses = DreamExperienceLearning.ToSenses(LatestLearningObservation);
        neuralTime -= dt;
        if (neuralTime <= 0f) {
            DreamNeuralEvolution.Step(library.brain, neuralSenses, neuralSums);
            neuralTime += .1f;
        }
        // Finish on the next tick so post-movement room-entry feedback belongs
        // to the same action interval that actually crossed the doorway.
        if (behaviorTime <= 0f || learningIntervalTime >= LearningObservationInterval)
            CompleteLearningInterval(LatestLearningObservation);
        if (behaviorTime <= 0f) {
            ChooseAction(DreamExperienceLearning.SelectBehavior(library, LatestLearningObservation, (float)random.NextDouble()));
        }
        BeginLearningInterval();
        Vector3 previousPosition = transform.position;
        int previousCollisionStops = CollisionStops;
        actionTime += dt;
        MoveRoot(dt, waypoint, hasWaypoint);
        RecordLearningOutcome(dt, previousPosition, previousCollisionStops, waypoint, hasWaypoint, observerVisible);
        PoseRig(dt);
    }

    private void ChooseAction(DreamMonsterBehavior behavior)
    {
        CurrentBehavior = behavior;
        // Outcomes decide which motion variants survive and run more often; a small
        // exploration budget still gives new, physically validated variants a trial.
        action = DreamExperienceLearning.SelectMotion(library, behavior, LatestLearningObservation, (float)random.NextDouble());
        actionTime = 0f;
        behaviorTime = action.holdSeconds;
        library.actionsPerformed = Math.Min(int.MaxValue - 1, library.actionsPerformed + 1);
        int signature = DreamMotionEvolution.Signature(action);
        var performed = new List<int>(library.performedSignatures ?? new int[0]);
        if (!performed.Contains(signature)) {
            if (performed.Count == DreamMotionEvolution.MaximumActions) performed.RemoveAt(0);
            performed.Add(signature); library.performedSignatures = performed.ToArray();
        }
    }

    private void MoveRoot(float dt, Vector3 waypoint, bool hasWaypoint)
    {
        Vector3 from = transform.position;
        bool supported = Physics.Raycast(from + Vector3.up * .13f, Vector3.down, out RaycastHit ground,
            .24f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && ground.normal.y >= .78f;
        IsGrounded = supported || controller.isGrounded;
        Vector3 offset = waypoint - from; offset.y = 0f;
        float distance = offset.magnitude;
        bool movingBehavior = DreamMotionEvolution.IsMovingBehavior(CurrentBehavior);
        float desiredSpeed = hasWaypoint && movingBehavior && supported && distance > .035f ? action.speed : 0f;
        // Neural motor output only scales down a validated gait; it cannot raise its speed limit.
        desiredSpeed *= Mathf.Lerp(.72f, 1f, (MotorResponse(3) + 1f) * .5f);
        if (CurrentBehavior == DreamMonsterBehavior.Stalk) desiredSpeed *= .65f;
        if (CurrentBehavior == DreamMonsterBehavior.Forage) desiredSpeed *= .8f;
        // Slow before turns: planted contacts stay close enough to the articulated legs.
        if (desiredSpeed > 0f) {
            float angle = Vector3.SignedAngle(transform.forward, offset, Vector3.up);
            float desiredTurn = Mathf.Clamp(angle * 2.8f, -75f, 75f);
            turnVelocity = Mathf.MoveTowards(turnVelocity, desiredTurn, 190f * dt);
            transform.Rotate(0f, Mathf.Clamp(turnVelocity * dt, -Mathf.Abs(angle), Mathf.Abs(angle)), 0f);
            desiredSpeed *= Mathf.Clamp01(1f - Mathf.Abs(angle) / 125f);
        } else turnVelocity = Mathf.MoveTowards(turnVelocity, 0f, 190f * dt);
        Vector3 desired = distance > .001f ? offset / distance * desiredSpeed : Vector3.zero;
        planarVelocity = Vector3.MoveTowards(planarVelocity, desired, DreamMotionEvolution.MaximumAcceleration * dt);
        Vector3 horizontal = planarVelocity * dt;
        if (horizontal.magnitude > distance && hasWaypoint) horizontal = offset;
        if (!supported) horizontal = Vector3.zero;
        if (horizontal.sqrMagnitude > .00000001f && !SweepClear(horizontal)) {
            horizontal = Vector3.zero; planarVelocity = Vector3.MoveTowards(planarVelocity, Vector3.zero, 2f * dt); CollisionStops++; SweepCollisionStops++;
        }
        if (IsGrounded && verticalVelocity < 0f) verticalVelocity = -.18f;
        verticalVelocity = Mathf.Max(-4f, verticalVelocity - 9.81f * dt);
        CollisionFlags flags = controller.Move(horizontal + Vector3.up * (verticalVelocity * dt));
        if ((flags & CollisionFlags.Sides) != 0 && horizontal.sqrMagnitude > .00000001f) {
            // The controller is the final swept collision authority. Its skin/contact recovery
            // can stop a move before a separate conservative query reports a surface hit.
            CollisionStops++; ControllerCollisionStops++;
        }
        if ((flags & CollisionFlags.Below) != 0) { verticalVelocity = -.18f; IsGrounded = true; }
        if ((flags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
        Speed = Vector3.ProjectOnPlane(transform.position - from, Vector3.up).magnitude / dt;
        stuckTime = desiredSpeed > .05f && Speed < .02f ? Mathf.Min(3f, stuckTime + dt) : Mathf.Max(0f, stuckTime - dt * 2f);
        previousSpeed = Mathf.MoveTowards(previousSpeed, Speed, .8f * dt);
        gaitBlend = Mathf.MoveTowards(gaitBlend, Speed > .012f ? 1f : 0f, 2.5f * dt);
        // Distance-coupled gait, so a collision does not make the feet run in place.
        if (Speed > .005f) gaitPhase += Speed * dt / Mathf.Max(.11f, action.stride * 2f);
    }

    private bool SweepClear(Vector3 displacement)
    {
        Vector3 bottom = transform.position + Vector3.up * (CollisionRadius + .025f);
        Vector3 top = transform.position + Vector3.up * (CollisionHeight - CollisionRadius);
        int count = Physics.CapsuleCastNonAlloc(bottom, top, CollisionRadius - .004f, displacement.normalized, sweepHits,
            displacement.magnitude + .012f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (sweepHits[i].collider != controller && sweepHits[i].normal.y < .76f) return false;
        // Reject unsupported next positions. There is no hopping or levitation over missing floors.
        return Physics.Raycast(transform.position + displacement + Vector3.up * .13f, Vector3.down, .24f,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }

    public void ShiftOrigin(Vector3 delta)
    {
        if (!initialized) return;
        bool enabled = controller.enabled;
        controller.enabled = false;
        transform.position -= delta;
        controller.enabled = enabled;
        foreach (Leg leg in legs) { leg.anchor -= delta; leg.start -= delta; leg.target -= delta; }
        ShiftLearningOrigin(delta);
    }

    private void BuildRig()
    {
        Material template = WorldAssets.GetLitTemplate();
        bodyMaterial = new Material(template);
        accentMaterial = new Material(WorldAssets.GetLitTemplate(true));
        darkMaterial = new Material(template);
        bodyMaterial.name = "Dream creature / local photo palette";
        accentMaterial.name = "Dream creature / markings";
        darkMaterial.name = "Dream creature / eyes";
        darkMaterial.color = new Color(.025f, .021f, .023f);
        if (bodyMaterial.HasProperty("_Smoothness")) bodyMaterial.SetFloat("_Smoothness", .17f);
        if (accentMaterial.HasProperty("_Smoothness")) accentMaterial.SetFloat("_Smoothness", .24f);
        rig = new GameObject("Grounded articulated rig").transform; rig.SetParent(transform, false);
        torso = Part("Torso", PrimitiveType.Capsule, rig, bodyMaterial);
        head = new GameObject("Head joint").transform; head.SetParent(rig, false);
        Transform skull = Part("Skull", PrimitiveType.Sphere, head, bodyMaterial);
        skull.localScale = new Vector3(.17f, .19f, .16f);
        for (int side = -1; side <= 1; side += 2) {
            Transform eye = Part("Eye", PrimitiveType.Sphere, head, darkMaterial);
            eye.localPosition = new Vector3(side * .046f, .022f, .071f); eye.localScale = new Vector3(.023f, .014f, .012f);
            if (morphology.kind == DreamCreatureBodyKind.Quadruped) {
                Transform ear = Part("Ear", PrimitiveType.Cube, head, accentMaterial);
                ear.localPosition = new Vector3(side * .06f, .094f, -.015f); ear.localScale = new Vector3(.032f, .06f, .022f);
                ear.localRotation = Quaternion.Euler(0f, 0f, side * 13f);
            }
        }
        if (morphology.kind == DreamCreatureBodyKind.Bird) {
            Transform beak = Part("Short angular beak", PrimitiveType.Cube, head, accentMaterial);
            beak.localPosition = new Vector3(0f, -.018f, .085f);
            beak.localScale = new Vector3(.045f, .035f, .055f);
            beak.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }
        if (morphology.kind == DreamCreatureBodyKind.Quadruped) {
            for (int i = 0; i < 4; i++) CreateLeg(i % 2 == 0 ? -1f : 1f, i < 2 ? .105f : -.105f);
            tail = Part("Low tail", PrimitiveType.Capsule, rig, accentMaterial);
        } else {
            CreateLeg(-1f, 0f); CreateLeg(1f, 0f);
            leftArm = Part(morphology.kind == DreamCreatureBodyKind.Bird ? "Folded left wing" : "Left arm", PrimitiveType.Capsule, rig, bodyMaterial);
            rightArm = Part(morphology.kind == DreamCreatureBodyKind.Bird ? "Folded right wing" : "Right arm", PrimitiveType.Capsule, rig, bodyMaterial);
        }

    }

    private Transform Part(string partName, PrimitiveType primitive, Transform parent, Material material)
    {
        GameObject part = GameObject.CreatePrimitive(primitive);
        part.name = partName; part.layer = 2;
        part.transform.SetParent(parent, false);
        Collider collider = part.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
        Renderer renderer = part.GetComponent<Renderer>(); renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        return part.transform;
    }

    private void CreateLeg(float side, float longitudinal)
    {
        var leg = new Leg {
            hipLocal = new Vector3(side * .085f, .33f, longitudinal),
            restLocal = new Vector3(side * .105f, .022f, longitudinal),
            upper = Part("Upper leg", PrimitiveType.Capsule, rig, bodyMaterial),
            lower = Part("Lower leg", PrimitiveType.Capsule, rig, accentMaterial),
            foot = Part("Contact foot", PrimitiveType.Cube, rig, bodyMaterial)
        };
        leg.foot.localScale = new Vector3(.062f, .035f, .095f);
        legs.Add(leg);
    }

    private void UpdateMorphology(float blend)
    {
        displayed.bodyRatio = Mathf.Lerp(displayed.bodyRatio, morphology.bodyRatio, blend);
        displayed.headRatio = Mathf.Lerp(displayed.headRatio, morphology.headRatio, blend);
        displayed.limbRatio = Mathf.Lerp(displayed.limbRatio, morphology.limbRatio, blend);
        displayed.widthRatio = Mathf.Lerp(displayed.widthRatio, morphology.widthRatio, blend);
        displayed.bodyColor = Color.Lerp(displayed.bodyColor, morphology.bodyColor, blend);
        displayed.accentColor = Color.Lerp(displayed.accentColor, morphology.accentColor, blend);
        // Colour is baked into the generated texture. White tint preserves photo-derived detail
        // instead of multiplying an already-coloured texture by the old dark body colour.
        bodyMaterial.color = Color.white; accentMaterial.color = Color.white;
        if (bodyMaterial.HasProperty("_BaseColor")) bodyMaterial.SetColor("_BaseColor", Color.white);
        if (accentMaterial.HasProperty("_BaseColor")) accentMaterial.SetColor("_BaseColor", Color.white);
        // A short pulse makes the accepted surface/shape transition readable even
        // in the backrooms' dim lighting, without adding renderers or colliders.
        if (accentMaterial.HasProperty("_EmissionColor")) {
            accentMaterial.SetColor("_EmissionColor", displayed.accentColor * EvolutionPulse * .85f);
        }
    }

    private void PoseRig(float dt)
    {
        DreamMotionSample pose = DreamMotionEvolution.Evaluate(action, actionTime);
        pose.headYaw = Mathf.Clamp(pose.headYaw + MotorResponse(0) * 12f, -38f, 38f);
        pose.headPitch = Mathf.Clamp(pose.headPitch + MotorResponse(1) * 8f, -20f, 26f);
        pose.armSweep = Mathf.Clamp(pose.armSweep + MotorResponse(2) * 10f, -24f, 24f);
        if (CurrentBehavior == DreamMonsterBehavior.Observe) pose.headYaw = Mathf.Clamp(neuralSenses.bearing * 38f, -38f, 38f);
        if (CurrentBehavior == DreamMonsterBehavior.Forage) { pose.headPitch = Mathf.Max(14f, pose.headPitch); pose.crouch = Mathf.Max(.035f, pose.crouch); }
        if (CurrentBehavior == DreamMonsterBehavior.Stalk) pose.crouch = Mathf.Max(.045f, pose.crouch);
        if (CurrentBehavior == DreamMonsterBehavior.Display) pose.armSweep = Mathf.Sin(actionTime * 1.3f) * 20f;
        if (dt > 0f) {
            Joint(ref headYaw, ref headYawVelocity, pose.headYaw, 75f, 240f, dt);
            Joint(ref headPitch, ref headPitchVelocity, pose.headPitch, 60f, 220f, dt);
            Joint(ref bodyLean, ref bodyLeanVelocity, pose.lean, 22f, 70f, dt);
            Joint(ref armSweep, ref armVelocity, pose.armSweep, 55f, 160f, dt);
            Joint(ref crouch, ref crouchVelocity, pose.crouch, .07f, .3f, dt);
        }
        bool quad = morphology.kind == DreamCreatureBodyKind.Quadruped;
        bool bird = morphology.kind == DreamCreatureBodyKind.Bird;
        float hipHeight = (quad ? .27f : bird ? .29f : .36f) + (displayed.limbRatio - 1f) * .055f;
        float shoulder = (quad ? .39f : bird ? .47f : .58f) + (displayed.bodyRatio - 1f) * .055f;
        rig.localPosition = Vector3.down * crouch;
        torso.localPosition = new Vector3(0f, shoulder - (quad ? .015f : .11f), quad ? -.015f : 0f);
        torso.localScale = quad ? new Vector3(.19f * displayed.widthRatio, .17f * displayed.bodyRatio, .22f) :
            new Vector3((bird ? .21f : .19f) * displayed.widthRatio, (bird ? .17f : .205f) * displayed.bodyRatio, .15f);
        torso.localRotation = Quaternion.Euler(quad ? 90f + bodyLean : bodyLean, 0f, 0f);
        head.localPosition = new Vector3(0f, quad ? shoulder + .075f : shoulder + .12f, quad ? .113f : .016f);
        head.localRotation = Quaternion.Euler(headPitch, headYaw, 0f);
        head.localScale = Vector3.one * Mathf.Lerp(.85f, 1.1f, Mathf.InverseLerp(.7f, 1.25f, displayed.headRatio));
        if (leftArm != null) {
            float swing = armSweep * .36f + Mathf.Sin(gaitPhase * Mathf.PI * 2f) * 5f * gaitBlend;
            SetArm(leftArm, -1f, shoulder, swing, bird);
            SetArm(rightArm, 1f, shoulder, -swing, bird);
        }
        if (tail != null) {
            tail.localPosition = new Vector3(0f, shoulder - .09f, -.165f);
            tail.localScale = new Vector3(.045f, .065f, .045f);
            tail.localRotation = Quaternion.Euler(72f, Mathf.Sin(actionTime * .5f) * 10f, 0f);
        }
        ActiveFootContacts = 0; FootSlip = 0f;
        for (int i = 0; i < legs.Count; i++) {
            Leg leg = legs[i]; leg.hipLocal.y = hipHeight;
            AnimateFoot(leg, i, dt);
            if (!leg.swinging) ActiveFootContacts++;
        }
        if (bodyDetails != null) {
            bodyDetails.localPosition = new Vector3(0f, shoulder - .09f, 0f);
            bodyDetails.localRotation = Quaternion.Euler(bodyLean, 0f, 0f);
        }
    }

    private void SetArm(Transform arm, float side, float shoulder, float swing, bool bird)
    {
        arm.localPosition = new Vector3(side * .135f, shoulder - .09f, 0f);
        arm.localScale = bird ? new Vector3(.065f, .11f, .10f) : new Vector3(.042f, .14f * displayed.limbRatio, .042f);
        arm.localRotation = Quaternion.Euler(swing, 0f, side * (bird ? 4f : -2f));
    }

    private float MotorResponse(int channel) => DreamMotionEvolution.MotorResponse(action, library.brain, neuralSenses, channel);

    private void AnimateFoot(Leg leg, int index, float dt)
    {
        Vector3 hip = rig.TransformPoint(leg.hipLocal);
        Vector3 rest = transform.TransformPoint(leg.restLocal);
        if (!leg.anchored) {
            leg.anchor = ProbeFoot(rest); leg.start = leg.target = leg.anchor; leg.anchored = true;
        }
        // One swinging leg at a time: bipeds always retain a stance foot; quadrupeds keep three.
        bool anotherSwing = false;
        foreach (Leg other in legs) if (other != leg && other.swinging) { anotherSwing = true; break; }
        float stretch = Vector3.ProjectOnPlane(rest - leg.anchor, Vector3.up).magnitude;
        if (!leg.swinging && !anotherSwing && IsGrounded && (stretch > action.stride * .75f || (Speed < .01f && stretch > .045f))) {
            leg.swinging = true; leg.phase = 0f; leg.start = leg.anchor;
            Vector3 lead = transform.forward * Mathf.Min(action.stride * .45f, Speed * .22f);
            leg.target = ProbeFoot(rest + lead);
            // Foot endpoints must remain inside the conservative collider footprint.
            Vector3 local = transform.InverseTransformPoint(leg.target);
            Vector2 plane = new Vector2(local.x, local.z);
            plane = Vector2.ClampMagnitude(plane, .18f);
            local.x = plane.x; local.z = plane.y;
            leg.target = ProbeFoot(transform.TransformPoint(local));
        }
        Vector3 foot;
        if (leg.swinging) {
            leg.phase = Mathf.Min(1f, leg.phase + dt * Mathf.Clamp(action.cadence * 3.2f, 2.2f, 4.5f));
            float t = leg.phase, smooth = t * t * t * (t * (t * 6f - 15f) + 10f);
            foot = Vector3.Lerp(leg.start, leg.target, smooth) + Vector3.up * (Mathf.Pow(Mathf.Sin(t * Mathf.PI), 2) * action.footLift);
            if (t >= 1f) { leg.anchor = leg.target; leg.swinging = false; }
        } else foot = leg.anchor;
        // A rapidly turning body cannot leave a foot outside its collision envelope. A reach
        // constraint releases/replants that contact and records the correction as slip.
        Vector3 localFoot = transform.InverseTransformPoint(foot);
        Vector2 horizontal = new Vector2(localFoot.x, localFoot.z);
        if (horizontal.magnitude > .178f) {
            Vector2 limited = Vector2.ClampMagnitude(horizontal, .178f);
            FootSlip = Mathf.Max(FootSlip, (horizontal - limited).magnitude);
            localFoot.x = limited.x; localFoot.z = limited.y;
            foot = ProbeFoot(transform.TransformPoint(localFoot));
            leg.anchor = foot; leg.swinging = false;
        }
        // Two-bone IK with a forward knee; segment lengths stay fixed across the pose.
        float upperLength = leg.hipLocal.y * .57f, lowerLength = leg.hipLocal.y * .57f;
        Vector3 direction = foot - hip;
        float distance = Mathf.Clamp(direction.magnitude, .03f, upperLength + lowerLength - .001f);
        Vector3 axis = direction.sqrMagnitude > .00001f ? direction.normalized : Vector3.down;
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
        float bend = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 bendDirection = morphology.kind == DreamCreatureBodyKind.Quadruped && leg.hipLocal.z > 0f ? -transform.forward : transform.forward;
        Vector3 kneeDirection = Vector3.ProjectOnPlane(bendDirection, axis).normalized;
        Vector3 knee = hip + axis * along + kneeDirection * bend;
        SetSegment(leg.upper, hip, knee, .039f);
        SetSegment(leg.lower, knee, foot, .029f);
        leg.foot.position = foot; leg.foot.rotation = transform.rotation;
    }

    private Vector3 ProbeFoot(Vector3 requested)
    {
        if (Physics.Raycast(new Vector3(requested.x, transform.position.y + .16f, requested.z), Vector3.down,
            out RaycastHit hit, .34f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.normal.y > .78f)
            return hit.point + Vector3.up * .018f;
        return new Vector3(requested.x, transform.position.y + .018f, requested.z);
    }

    private static void SetSegment(Transform segment, Vector3 a, Vector3 b, float width)
    {
        Vector3 delta = b - a;
        segment.position = (a + b) * .5f;
        segment.rotation = Quaternion.FromToRotation(Vector3.up, delta.normalized);
        segment.localScale = new Vector3(width, delta.magnitude * .5f, width);
    }

    private static void Joint(ref float angle, ref float velocity, float target, float maxSpeed, float maxAcceleration, float dt)
    {
        float difference = target - angle;
        float brakingSpeed = Mathf.Sqrt(2f * maxAcceleration * Mathf.Abs(difference));
        float desired = Mathf.Sign(difference) * Mathf.Min(maxSpeed, Mathf.Min(Mathf.Abs(difference) * 6f, brakingSpeed));
        velocity = Mathf.MoveTowards(velocity, desired, maxAcceleration * dt);
        angle += velocity * dt;
    }

    private void RefreshCreatedAppearance(DreamCreatureMorphology candidate)
    {
        int newSurfaceSignature = DreamSurfaceEvolution.Signature(candidate.surface);
        if (generatedSurface == null || newSurfaceSignature != surfaceSignature) {
            Texture2D replacement = DreamSurfaceEvolution.CreateTexture(candidate.surface, DreamSurfaceEvolution.TextureSize(candidate.surface));
            replacement.name = "Dream creature generated surface / " + newSurfaceSignature;
            BindSurface(bodyMaterial, replacement); BindSurface(accentMaterial, replacement);
            Texture2D previous = generatedSurface;
            generatedSurface = replacement; surfaceSignature = newSurfaceSignature;
            Release(previous);
        }
        int newBodySignature = DreamBodyPlanEvolution.Signature(candidate.bodyPlan);
        if (GeneratedDetailCount == 0 || newBodySignature != bodyPlanSignature) {
            Mesh bodyMesh = DreamBodyPlanEvolution.CreateMesh(candidate.bodyPlan, DreamBodyAnchor.Body);
            Mesh headMesh = DreamBodyPlanEvolution.CreateMesh(candidate.bodyPlan, DreamBodyAnchor.Head);
            ReleaseDetails(ref bodyDetails, ref generatedBodyMesh);
            ReleaseDetails(ref headDetails, ref generatedHeadMesh);
            generatedBodyMesh = bodyMesh; generatedHeadMesh = headMesh;
            bodyDetails = AttachDetails("Generated body structure", rig, bodyMesh);
            headDetails = AttachDetails("Generated head structure", head, headMesh);
            if (bodyDetails != null) {
                float shoulder = (candidate.kind == DreamCreatureBodyKind.Quadruped ? .39f : candidate.kind == DreamCreatureBodyKind.Bird ? .47f : .58f) + (displayed.bodyRatio - 1f) * .055f;
                bodyDetails.localPosition = new Vector3(0f, shoulder - .09f, 0f);
                bodyDetails.localRotation = Quaternion.Euler(bodyLean, 0f, 0f);
            }
            bodyPlanSignature = newBodySignature;
            GeneratedDetailCount = candidate.bodyPlan.instructions.Count;
        }
    }

    private static void BindSurface(Material material, Texture2D texture)
    {
        material.mainTexture = texture;
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        material.color = Color.white;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
    }

    private Transform AttachDetails(string objectName, Transform parent, Mesh mesh)
    {
        if (mesh == null) return null;
        var part = new GameObject(objectName); part.layer = 2;
        part.transform.SetParent(parent, false);
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = part.AddComponent<MeshRenderer>(); renderer.sharedMaterial = accentMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        return part.transform;
    }

    private static void ReleaseDetails(ref Transform root, ref Mesh mesh)
    {
        if (root != null) {
            // Destroy is deferred during play, so disable the obsolete renderer in the same frame.
            root.gameObject.SetActive(false); Release(root.gameObject); root = null;
        }
        Release(mesh); mesh = null;
    }

    private static void Release(UnityEngine.Object resource)
    {
        if (resource == null) return;
        if (Application.isPlaying) Destroy(resource); else DestroyImmediate(resource);
    }

    private void OnDestroy()
    {
        ReleaseDetails(ref bodyDetails, ref generatedBodyMesh);
        ReleaseDetails(ref headDetails, ref generatedHeadMesh);
        Release(generatedSurface); generatedSurface = null;
        Release(bodyMaterial); Release(accentMaterial); Release(darkMaterial);
    }
}
