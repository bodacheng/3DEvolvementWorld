#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class DreamLearningChecks
{
    public static void ValidateAlgorithms()
    {
        DreamMotionLibrary trained = DreamMotionEvolution.CreateDefault(1813);
        DreamMotionLibrary frozen = DreamMotionEvolution.Clone(trained);
        int initialCircuit = DreamNeuralEvolution.Signature(trained.brain);
        string untouched = JsonUtility.ToJson(frozen.learning);
        for (int i = 0; i < 80; i++) DreamMotionEvolution.TryEvolve(frozen, i * 131);
        Require(JsonUtility.ToJson(frozen.learning) == untouched && DreamNeuralEvolution.Signature(frozen.brain) == initialCircuit,
            "elapsed evolution pulses invented experience or changed an untrained policy");

        // A small deterministic environment, independent of the Q update: movements change
        // separation/route progress; the player's closing or fleeing changes the useful response.
        // Training and evaluation use disjoint random seeds. The frozen clone gets the same
        // observations, action rolls and outcome noise but receives no transition updates.
        SeedEvidence(trained, 70);
        float trainedReturn = Evaluate(trained, 82131, 900, out int trainedCorrect);
        float frozenReturn = Evaluate(frozen, 82131, 900, out int frozenCorrect);
        Require(trainedReturn > frozenReturn + .20f && trainedCorrect > frozenCorrect + 250,
            "experience did not improve held-out return over an identical frozen initial policy: " + trainedReturn + " vs " + frozenReturn);
        Require(DreamNeuralEvolution.Signature(trained.brain) != initialCircuit,
            "experience changed counters without training the neural circuit");
        Require(MostFrequentChoice(trained, Context(0), 73) == DreamMonsterBehavior.Retreat &&
            MostFrequentChoice(trained, Context(1), 73) == DreamMonsterBehavior.Approach &&
            MostFrequentChoice(trained, Context(2), 73) == DreamMonsterBehavior.Explore,
            "player approach/fleeing and environment context did not lead to different learned choices");

        DreamMotionLibrary opposite = DreamMotionEvolution.CreateDefault(1813);
        DreamLearningObservation same = Context(1);
        for (int round = 0; round < 80; round++) foreach (DreamMotionGenome motion in opposite.actions)
            DreamExperienceLearning.RecordTransition(opposite, same, motion.behavior, DreamMotionEvolution.Signature(motion),
                motion.behavior == DreamMonsterBehavior.Retreat ? .9f : -.7f, same, 2f);
        Require(MostFrequentChoice(opposite, same, 99) == DreamMonsterBehavior.Retreat,
            "different observed outcomes under identical senses did not change the learned choice");

        DreamNeuralGenome poorCandidate = DreamNeuralEvolution.Clone(trained.brain);
        for (int output = DreamNeuralEvolution.InputCount; output < DreamNeuralEvolution.HiddenStart; output++)
            poorCandidate.neurons[output].bias = -2f;
        foreach (DreamSynapse edge in poorCandidate.synapses)
            if (edge.to < DreamNeuralEvolution.HiddenStart) edge.weight = 0f;
        Require(!DreamNeuralEvolution.CanPromote(trained.brain, poorCandidate, trained.learning,
            out float incumbentLoss, out float poorLoss) && poorLoss > incumbentLoss,
            "a physically valid but worse neural candidate was promoted without measured improvement");

        DreamLearningState restored = JsonUtility.FromJson<DreamLearningState>(JsonUtility.ToJson(trained.learning));
        Require(DreamExperienceLearning.IsValid(restored), "valid JSON learning archive was rejected");
        DreamMotionLibrary roundtrip = DreamMotionEvolution.Clone(JsonUtility.FromJson<DreamMotionLibrary>(JsonUtility.ToJson(trained)));
        Require(JsonUtility.ToJson(roundtrip.learning) == JsonUtility.ToJson(trained.learning), "JSON/cloning lost learned values or replay memories");
        Require(Mathf.Abs(Evaluate(roundtrip, 901, 240, out _) - Evaluate(trained, 901, 240, out _)) < .00001f,
            "restoring the learned archive changed held-out decisions");
        DreamLearningState isolated = DreamExperienceLearning.Clone(trained.learning);
        isolated.qValues[0] += .25f;
        Require(isolated.qValues[0] != trained.learning.qValues[0], "learning clone aliases its source values");
        isolated = DreamExperienceLearning.Clone(trained.learning); isolated.qValues[0] = float.NaN;
        Require(!DreamExperienceLearning.IsValid(isolated), "NaN action value accepted");
        isolated = DreamExperienceLearning.Clone(trained.learning); isolated.visits = new int[1];
        Require(!DreamExperienceLearning.IsValid(isolated), "wrong-sized visit table accepted");
        isolated = DreamExperienceLearning.Clone(trained.learning); isolated.transitions = -1;
        Require(!DreamExperienceLearning.IsValid(isolated), "negative experience count accepted");
        isolated = DreamExperienceLearning.Clone(trained.learning); isolated.replay[0].after.distance = float.PositiveInfinity;
        Require(!DreamExperienceLearning.IsValid(isolated), "nonfinite replay observation accepted");
        isolated = DreamExperienceLearning.Clone(trained.learning); isolated.motionOutcomes[0].stateVisits = new int[1];
        Require(!DreamExperienceLearning.IsValid(isolated), "malformed motion outcome table accepted");
        isolated = DreamExperienceLearning.Clone(trained.learning); isolated.motionOutcomes[0].stateRewardRates[0] = float.NaN;
        Require(!DreamExperienceLearning.IsValid(isolated), "nonfinite duration-normalized motor evidence accepted");
        Require(trained.learning.replay.Count <= 192 && trained.learning.successes.Count <= 48 && trained.learning.validation.Count <= 48,
            "experience replay or successful/held-out archives grew beyond their finite budget");
        isolated = DreamExperienceLearning.Clone(trained.learning);
        while (isolated.replay.Count <= 192) isolated.replay.Add(isolated.replay[0]);
        Require(!DreamExperienceLearning.IsValid(isolated), "over-budget replay accepted");

        string beforeInvalid = JsonUtility.ToJson(trained.learning);
        Require(!DreamExperienceLearning.RecordTransition(trained, same, DreamMonsterBehavior.Explore, 1, float.NaN, same, 2f) &&
            JsonUtility.ToJson(trained.learning) == beforeInvalid, "invalid transition corrupted the live learning archive");
        Require(!DreamExperienceLearning.RecordTransition(trained, same, DreamMonsterBehavior.Explore, 1, 1f, same, 0f),
            "zero-duration transition fabricated a successful experience");

        ValidateDurationMigration();
        ValidateRetention(trained);
        Debug.Log("DREAM_LEARNING_ALGORITHMS_PASS: held-out mean return trained=" + trainedReturn.ToString("F3") +
            " frozen=" + frozenReturn.ToString("F3") + "; context-dependent decisions; outcome-dependent learning; neural weight training; " +
            "useful action retention; v1 duration migration and equal-rate motion comparison; bounded replay; exact JSON clone; invalid-data guards.");
    }

    private static void ValidateDurationMigration()
    {
        DreamMotionLibrary legacy = DreamMotionEvolution.CreateDefault(615);
        DreamMotionGenome original = legacy.actions[0];
        DreamLearningObservation context = Context(2);
        int originalSignature = DreamMotionEvolution.Signature(original);
        for (int sample = 0; sample < 12; sample++)
            DreamExperienceLearning.RecordTransition(legacy, context, original.behavior, originalSignature, .8f, context, 2f);
        legacy.learning.version = 1;
        // Simulate a real old archive with no duration statistics. Migration must
        // derive them from retained actual episodes, preserving all learned values.
        foreach (DreamMotionOutcome outcome in legacy.learning.motionOutcomes) {
            outcome.rateTrials = 0; outcome.rewardRateSum = 0f;
            outcome.stateRateVisits = null; outcome.stateRewardRates = null;
        }
        DreamMotionLibrary migrated = DreamMotionEvolution.Clone(JsonUtility.FromJson<DreamMotionLibrary>(JsonUtility.ToJson(legacy)));
        Require(migrated.learning.version == DreamExperienceLearning.CurrentVersion && DreamExperienceLearning.IsValid(migrated.learning),
            "version1 motor history did not migrate to a valid duration-normalized archive");
        Require(migrated.learning.transitions == legacy.learning.transitions &&
            migrated.learning.rewardTotal == legacy.learning.rewardTotal && migrated.learning.replay.Count == legacy.learning.replay.Count &&
            migrated.learning.validation.Count == legacy.learning.validation.Count && migrated.learning.successes.Count == legacy.learning.successes.Count,
            "duration migration discarded measured experience or its counters");
        for (int i = 0; i < legacy.learning.qValues.Length; i++)
            Require(migrated.learning.qValues[i] == legacy.learning.qValues[i] && migrated.learning.visits[i] == legacy.learning.visits[i],
                "duration migration changed the existing learned behavior policy");
        DreamMotionOutcome oldOutcome = DreamExperienceLearning.FindOutcome(migrated.learning, originalSignature);
        Require(oldOutcome.trials == 12 && oldOutcome.rateTrials == 12 &&
            Mathf.Abs(DreamExperienceLearning.MotionContextRate(oldOutcome, DreamExperienceLearning.StateIndex(context)) - .4f) < .00001f,
            "migration duplicated success copies or failed to use the original2-second episode durations");
        DreamMotionGenome shorter = DreamMotionEvolution.CloneAction(original);
        shorter.generation = 1; shorter.motorBias.w = .2f; migrated.actions.Add(shorter);
        int shorterSignature = DreamMotionEvolution.Signature(shorter);
        for (int sample = 0; sample < 12; sample++)
            DreamExperienceLearning.RecordTransition(migrated, context, shorter.behavior, shorterSignature, .3f, context, .75f);
        DreamMotionOutcome newOutcome = DreamExperienceLearning.FindOutcome(migrated.learning, shorterSignature);
        Require(Mathf.Abs(DreamExperienceLearning.MotionContextRate(oldOutcome, DreamExperienceLearning.StateIndex(context)) -
            DreamExperienceLearning.MotionContextRate(newOutcome, DreamExperienceLearning.StateIndex(context))) < .00001f &&
            Mathf.Abs(DreamExperienceLearning.RetentionScore(migrated.learning, original) - DreamExperienceLearning.RetentionScore(migrated.learning, shorter)) < .00001f,
            "equal physical reward rates ranked differently solely because windows were2seconds versus .75seconds");
        for (int sample = 0; sample < 12; sample++)
            DreamExperienceLearning.RecordTransition(migrated, context, shorter.behavior, shorterSignature, .45f, context, .75f);
        Require(DreamMotionEvolution.Signature(DreamExperienceLearning.SelectMotion(migrated, shorter.behavior, context, .99f)) == shorterSignature,
            "better short-window motor outcomes remained suppressed by larger legacy raw rewards");
        string migratedJson = JsonUtility.ToJson(migrated.learning);
        Require(JsonUtility.ToJson(DreamExperienceLearning.Clone(JsonUtility.FromJson<DreamLearningState>(migratedJson))) == migratedJson,
            "version2 duration statistics were rebuilt or changed on normal save/load");

        // A valid old champion whose exact intervals have expired is retained,
        // without pretending its elapsed durations are known.
        legacy = DreamMotionEvolution.CreateDefault(711);
        DreamMotionGenome forgotten = DreamMotionEvolution.CloneAction(legacy.actions[0]);
        forgotten.generation = 1; forgotten.motorBias.x = .3f; legacy.actions.Add(forgotten);
        int forgottenSignature = DreamMotionEvolution.Signature(forgotten);
        for (int sample = 0; sample < 5; sample++)
            DreamExperienceLearning.RecordTransition(legacy, context, forgotten.behavior, forgottenSignature, .6f, context, 2f);
        legacy.learning.version = 1;
        legacy.learning.replay.Clear(); legacy.learning.validation.Clear(); legacy.learning.successes.Clear();
        migrated = DreamMotionEvolution.Clone(legacy);
        DreamMotionOutcome unknownDuration = DreamExperienceLearning.FindOutcome(migrated.learning, forgottenSignature);
        Require(unknownDuration.rateTrials == 0 && unknownDuration.trials == 5 && unknownDuration.rewardSum > 0f,
            "legacy duration migration invented evidence or erased successful raw history");
        for (int trial = 0; trial < 100; trial++) DreamMotionEvolution.TryEvolve(migrated, 17 + trial * 71);
        Require(migrated.actions.Exists(action => DreamMotionEvolution.Signature(action) == forgottenSignature),
            "migration allowed a known effective legacy motor variant to be discarded before reobservation");
    }

    // Shared evidence fixture for neural/motion stress checks. Each candidate executes in
    // the controlled environment before it can accumulate successful outcome statistics.
    public static void SeedEvidence(DreamMotionLibrary library, int rounds)
    {
        var random = new System.Random(unchecked(3907 + library.learning.transitions * 31));
        for (int round = 0; round < rounds; round++)
        for (int context = 0; context < 3; context++)
        {
            DreamLearningObservation before = Context(context);
            before.distance += ((float)random.NextDouble() - .5f) * .2f;
            foreach (DreamMotionGenome motion in library.actions)
            {
                float reward = ExecuteEpisode(before, motion.behavior, random, out DreamLearningObservation after);
                Require(DreamExperienceLearning.RecordTransition(library, before, motion.behavior,
                    DreamMotionEvolution.Signature(motion), reward, after, 2f), "valid controlled experience was rejected");
            }
        }
    }

    private static DreamLearningObservation Context(int context) => new DreamLearningObservation {
        visible = context < 2, hasWaypoint = true, grounded = true, distance = 3.2f,
        playerApproach = context == 0 ? .8f : context == 1 ? -.8f : 0f,
        playerSpeed = context < 2 ? .8f : 0f, speed = .12f, bearing = .25f
    };

    private static float ExecuteEpisode(DreamLearningObservation before, DreamMonsterBehavior behavior, System.Random random,
        out DreamLearningObservation after)
    {
        after = before;
        float noise = ((float)random.NextDouble() - .5f) * .025f;
        if (!before.visible)
        {
            float progress = behavior == DreamMonsterBehavior.Explore ? .20f :
                behavior == DreamMonsterBehavior.Avoid ? .035f : 0f;
            after.speed = progress * .5f;
            return progress * 4f - .12f + noise;
        }
        float movement = behavior == DreamMonsterBehavior.Approach ? -.20f :
            behavior == DreamMonsterBehavior.Retreat ? .20f : 0f;
        after.distance = before.distance + movement;
        after.speed = Mathf.Abs(movement) * .5f;
        float targetSeparation = before.playerApproach > 0f ? 4.5f : 2f;
        // Reward the actor's measured displacement toward a useful separation, excluding
        // displacement caused by the player, exactly as in a sampled physical trajectory.
        float progressTowardTarget = Mathf.Abs(before.distance - targetSeparation) - Mathf.Abs(after.distance - targetSeparation);
        return progressTowardTarget * 4f - .12f + noise;
    }

    private static float Evaluate(DreamMotionLibrary library, int seed, int episodes, out int correct)
    {
        var random = new System.Random(seed); float total = 0f; correct = 0;
        for (int i = 0; i < episodes; i++)
        {
            int context = random.Next(3);
            DreamLearningObservation before = Context(context);
            before.distance += ((float)random.NextDouble() - .5f) * .18f;
            DreamMonsterBehavior choice = DreamExperienceLearning.SelectBehavior(library, before, (float)random.NextDouble());
            DreamMonsterBehavior ideal = context == 0 ? DreamMonsterBehavior.Retreat : context == 1 ? DreamMonsterBehavior.Approach : DreamMonsterBehavior.Explore;
            if (choice == ideal) correct++;
            total += ExecuteEpisode(before, choice, random, out _);
        }
        return total / episodes;
    }

    private static DreamMonsterBehavior MostFrequentChoice(DreamMotionLibrary library, DreamLearningObservation observation, int seed)
    {
        var counts = new int[DreamNeuralEvolution.BehaviorCount]; var random = new System.Random(seed);
        for (int i = 0; i < 300; i++) counts[(int)DreamExperienceLearning.SelectBehavior(library, observation, (float)random.NextDouble())]++;
        int best = 0;
        for (int i = 1; i < counts.Length; i++) if (counts[i] > counts[best]) best = i;
        return (DreamMonsterBehavior)best;
    }

    private static void ValidateRetention(DreamMotionLibrary source)
    {
        DreamMotionLibrary library = DreamMotionEvolution.Clone(source);
        DreamMotionGenome champion = DreamMotionEvolution.CloneAction(library.actions.Find(a => a.behavior == DreamMonsterBehavior.Approach));
        champion.id = 7000; champion.generation = 2; champion.speed += .005f;
        int championSignature = DreamMotionEvolution.Signature(champion);
        library.actions.Add(champion);
        DreamLearningObservation context = Context(1);
        for (int round = 0; round < 100; round++)
            DreamExperienceLearning.RecordTransition(library, context, champion.behavior, championSignature, 1f, context, 2f);
        for (int proposal = 0; proposal < 180; proposal++)
        {
            DreamMotionEvolution.TryEvolve(library, 311 + proposal * 137);
            if (proposal % 8 == 0) SeedEvidence(library, 1);
            Require(library.actions.Exists(a => DreamMotionEvolution.Signature(a) == championSignature),
                "later evolution evicted a successful learned motion");
        }
        Require(library.actions.Count == DreamMotionEvolution.MaximumActions,
            "retention fixture never exercised a full action archive");
        int championChoices = 0;
        for (int i = 0; i < 100; i++)
            if (DreamMotionEvolution.Signature(DreamExperienceLearning.SelectMotion(library, champion.behavior, context, (i + .5f) / 100f)) == championSignature)
                championChoices++;
        Require(championChoices > 85, "successful movement sequence was retained but not preferred during action selection");
        Require(MostFrequentChoice(library, context, 117) == DreamMonsterBehavior.Approach,
            "later evolution destroyed the previously effective contextual behavior");
    }

    public static void ValidateRuntime()
    {
        Vector3 origin = new Vector3(7500f, 0f, 7500f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = origin + Vector3.down * .05f;
        floor.transform.localScale = new Vector3(20f, .1f, 20f);
        GameObject actor = new GameObject("Learning physical outcome fixture");
        GameObject wall = null;
        try
        {
            DreamMonsterAgent agent = actor.AddComponent<DreamMonsterAgent>();
            agent.Initialize(new DreamCreatureMorphology(), DreamMotionEvolution.CreateDefault(501), origin, 501);
            Physics.SyncTransforms();
            for (int frame = 0; frame < 18; frame++)
                agent.Tick(.05f, origin + Vector3.forward * 4f, true, origin + Vector3.right * 6f, false);
            Require(agent.MotionLibrary.learning.transitions >= 1 && agent.MotionLibrary.learning.transitions <= 2,
                "faster learning failed to record an actual sub-second action interval");
            for (int frame = 0; frame < 1000; frame++)
                agent.Tick(.05f, origin + Vector3.forward * 4f, true, origin + Vector3.right * 6f, false);
            Require(agent.MotionLibrary.learning.transitions > 8 && agent.MotionLibrary.learning.rewardedTransitions > 0 &&
                Vector3.Distance(agent.Position, origin) > .2f, "real locomotion did not create measured learning outcomes");
            Require(agent.LatestLearningObservation.distance == 10f && agent.LatestLearningObservation.bearing == 0f &&
                agent.LatestLearningObservation.playerApproach == 0f, "hidden player's position leaked into the learning observation");

            // Pausing preserves learned weights and all replay/statistics while locomotion can continue.
            agent.LearningEnabled = false;
            string paused = JsonUtility.ToJson(agent.MotionLibrary.learning);
            int pausedCircuit = agent.NeuralSignature;
            for (int frame = 0; frame < 120; frame++)
                agent.Tick(.05f, origin, true, origin + Vector3.right * (6f - frame * .025f), true);
            Require(JsonUtility.ToJson(agent.MotionLibrary.learning) == paused && agent.NeuralSignature == pausedCircuit,
                "paused actor continued training its policy or replay archive");
            agent.LearningEnabled = true;

            // Observer velocity is inferred from observed world movement, separately from the actor's movement.
            Vector3 observerStart = agent.Position + Vector3.right * 5f;
            for (int frame = 0; frame < 30; frame++)
                agent.Tick(.05f, agent.Position, false, observerStart - Vector3.right * frame * .025f, true);
            Require(agent.LatestLearningObservation.playerApproach > .1f, "approaching visible player did not reach the learner");
            for (int frame = 0; frame < 35; frame++)
                agent.Tick(.05f, agent.Position, false, observerStart + Vector3.right * frame * .025f, true);
            Require(agent.LatestLearningObservation.playerApproach < -.1f, "retreating visible player did not reach the learner");

            agent.LearningEnabled = false;
            for (int frame = 0; frame < 20; frame++)
                agent.Tick(.05f, agent.Position, false, observerStart, true);
            agent.LearningEnabled = true;
            int stationaryExperiences = agent.MotionLibrary.learning.transitions;
            int seenTransitions = stationaryExperiences;
            Vector3 stationaryPosition = agent.Position;
            for (int frame = 0; frame < 120; frame++)
            {
                agent.Tick(.05f, agent.Position, false, observerStart - Vector3.right * frame * .01f, true);
                if (agent.MotionLibrary.learning.transitions != seenTransitions)
                {
                    Require(agent.MotionLibrary.learning.lastReward <= .001f,
                        "stationary actor received positive movement credit from the player's movement");
                    seenTransitions = agent.MotionLibrary.learning.transitions;
                }
            }
            Require(seenTransitions > stationaryExperiences && Vector3.Distance(stationaryPosition, agent.Position) < .02f,
                "stationary player-motion credit fixture did not complete a genuinely stationary interval");

            agent.LearningEnabled = false; agent.LearningEnabled = true;
            int beforeRebase = agent.MotionLibrary.learning.transitions;
            for (int frame = 0; frame < 8; frame++) agent.Tick(.05f, agent.Position, false, observerStart, true);
            agent.ShiftOrigin(Vector3.right * .2f);
            agent.Tick(.05f, agent.Position, false, observerStart - Vector3.right * .2f, true);
            Require(agent.MotionLibrary.learning.transitions == beforeRebase &&
                Mathf.Abs(agent.LatestLearningObservation.playerApproach) < .001f,
                "origin shift fabricated an outcome or a player-velocity observation");

            DreamMotionLibrary checkpoint = agent.CaptureMotionLibrary();
            DreamCreatureMorphology morphology = agent.CaptureMorphology();
            DreamMotionLibrary changed = DreamMotionEvolution.Clone(checkpoint);
            SeedEvidence(changed, 4);
            Require(agent.ApplyEvolution(morphology, changed), "valid learned policy could not bind to live actor");
            Require(agent.ApplyEvolution(morphology, checkpoint) &&
                JsonUtility.ToJson(agent.CaptureMotionLibrary().learning) == JsonUtility.ToJson(checkpoint.learning),
                "rollback did not restore exact learned values/replay statistics");

            // A real obstacle must yield collision observations and a cost, not just fabricated reward tests.
            agent.ShiftOrigin(agent.Position - origin);
            wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.position = origin + new Vector3(0f, .65f, .62f);
            wall.transform.localScale = new Vector3(5f, 1.3f, .1f);
            Physics.SyncTransforms();
            int collisionsBefore = agent.CollisionStops;
            bool sensedObstruction = false, observedCost = false;
            for (int frame = 0; frame < 1400; frame++)
            {
                agent.Tick(.05f, origin + Vector3.forward * 3f, true, origin + Vector3.right * 7f, false);
                sensedObstruction |= agent.LatestLearningObservation.stuck > .1f;
                observedCost |= agent.MotionLibrary.learning.lastReward < -.05f;
            }
            Require(agent.CollisionStops > collisionsBefore && sensedObstruction && observedCost,
                "actual collision/stall failed to reach learning senses and measured reward");
            bool archivedCollisionCost = agent.MotionLibrary.learning.replay.Exists(experience =>
                (experience.before.stuck > .1f || experience.after.stuck > .1f) && experience.reward < -.15f) ||
                agent.MotionLibrary.learning.validation.Exists(experience =>
                    (experience.before.stuck > .1f || experience.after.stuck > .1f) && experience.reward < -.15f);
            Require(archivedCollisionCost, "negative physical obstruction outcome was not retained in a real transition");
            Require(agent.Position.z < origin.z + .62f, "learning bypassed the collision safety controller");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(actor); UnityEngine.Object.DestroyImmediate(floor);
            if (wall != null) UnityEngine.Object.DestroyImmediate(wall);
        }
        ValidateMeasuredMotorVariants();
        Debug.Log("DREAM_LEARNING_RUNTIME_PASS: real displacement rewards, physical obstruction costs, observed player trend, hidden-player masking, " +
            "sub-second observations, measured motor variant selection, no stationary/player-motion credit, rebase interval reset, pause and exact learned-state rollback.");
    }

    private static void ValidateMeasuredMotorVariants()
    {
        Vector3 origin = new Vector3(7600f, 0f, 7600f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = origin + Vector3.down * .05f;
        floor.transform.localScale = new Vector3(20f, .1f, 20f);
        var actors = new GameObject[2]; var agents = new DreamMonsterAgent[2];
        var programs = new DreamMotionGenome[2];
        try {
            for (int variant = 0; variant < 2; variant++) {
                var library = DreamMotionEvolution.CreateDefault(710);
                DreamMotionGenome motion = library.actions[0]; motion.holdSeconds = 12f; motion.generation = 1;
                motion.motorBias.w = variant == 0 ? .5f : -.5f;
                programs[variant] = DreamMotionEvolution.CloneAction(motion);
                actors[variant] = new GameObject("Measured motor variant " + variant);
                agents[variant] = actors[variant].AddComponent<DreamMonsterAgent>();
                agents[variant].Initialize(new DreamCreatureMorphology(), library, origin + Vector3.right * variant * 3f, 710);
                typeof(DreamMonsterAgent).GetMethod("ChooseAction", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(agents[variant], new object[] { DreamMonsterBehavior.Explore });
            }
            Physics.SyncTransforms();
            for (int frame = 0; frame < 220; frame++) for (int variant = 0; variant < 2; variant++)
                agents[variant].Tick(.02f, origin + Vector3.right * variant * 3f + Vector3.forward * 5f,
                    true, origin + Vector3.right * 8f, false);
            Require(agents[0].Position.z > agents[1].Position.z + .025f,
                "different motor synapses did not cause different actual grounded locomotion");
            Require(agents[0].MotionLibrary.learning.rewardTotal > agents[1].MotionLibrary.learning.rewardTotal + .015f,
                "more effective actual motor movement earned no additional measured reward");
            DreamMotionLibrary combined = DreamMotionEvolution.CreateDefault(710);
            combined.actions[0] = programs[0]; combined.actions.Add(programs[1]);
            for (int variant = 0; variant < 2; variant++) {
                var episodes = new List<DreamLearningExperience>(agents[variant].MotionLibrary.learning.replay);
                episodes.AddRange(agents[variant].MotionLibrary.learning.validation);
                foreach (DreamLearningExperience episode in episodes)
                    DreamExperienceLearning.RecordTransition(combined, episode.before, DreamMonsterBehavior.Explore,
                        episode.motionSignature, episode.reward, episode.after, episode.seconds);
            }
            int winner = DreamMotionEvolution.Signature(programs[0]);
            Require(DreamMotionEvolution.Signature(DreamExperienceLearning.SelectMotion(combined, DreamMonsterBehavior.Explore,
                agents[0].LatestLearningObservation, .99f)) == winner,
                "measured motor experience did not select the more effective motor synapses");
            for (int trial = 0; trial < 80; trial++) DreamMotionEvolution.TryEvolve(combined, 170 + trial * 31);
            Require(combined.actions.Exists(action => DreamMotionEvolution.Signature(action) == winner),
                "later evolution discarded the physically measured motor winner");
        } finally {
            foreach (GameObject actor in actors) if (actor != null) UnityEngine.Object.DestroyImmediate(actor);
            UnityEngine.Object.DestroyImmediate(floor);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Dream learning: " + message);
    }
}
#endif
