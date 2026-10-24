using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class EvolvingVoxelGame
{
    [Serializable]
    private sealed class DreamRoomExperience
    {
        public long x, z;
        public int visits;
        public int[] observedPlayerExits = new int[4];
    }

    [Serializable]
    private sealed class DreamSpatialMemory
    {
        public int version = 1;
        public List<DreamRoomExperience> rooms = new List<DreamRoomExperience>();
    }

    private const int DreamRememberedRoomLimit = 128;

    private static DreamSpatialMemory CloneDreamSpatialMemory(DreamSpatialMemory source)
    {
        var result = new DreamSpatialMemory();
        if (source == null || source.version != 1 || source.rooms == null) return result;
        var seen = new HashSet<BackroomsTopology.Key>();
        for (int i = Math.Max(0, source.rooms.Count - DreamRememberedRoomLimit); i < source.rooms.Count; i++) {
            DreamRoomExperience room = source.rooms[i];
            if (room == null || Math.Abs((double)room.x) >= long.MaxValue / 8.0 ||
                Math.Abs((double)room.z) >= long.MaxValue / 8.0 || !seen.Add(new BackroomsTopology.Key(room.x, room.z))) continue;
            var copy = new DreamRoomExperience { x = room.x, z = room.z, visits = Mathf.Clamp(room.visits, 0, 1000000) };
            if (room.observedPlayerExits != null)
                for (int direction = 0; direction < Math.Min(4, room.observedPlayerExits.Length); direction++)
                    copy.observedPlayerExits[direction] = Mathf.Clamp(room.observedPlayerExits[direction], 0, 1000000);
            result.rooms.Add(copy);
        }
        return result;
    }

    private static DreamRoomExperience FindDreamRoomExperience(DreamSpatialMemory memory, BackroomsTopology.Key key)
    {
        if (memory?.rooms == null) return null;
        foreach (DreamRoomExperience room in memory.rooms)
            if (room.x == key.X && room.z == key.Z) return room;
        return null;
    }

    private static DreamRoomExperience RememberDreamRoom(DreamCreatureLineage lineage, BackroomsTopology.Key key)
    {
        if (lineage.spatial == null) lineage.spatial = new DreamSpatialMemory();
        DreamRoomExperience room = FindDreamRoomExperience(lineage.spatial, key);
        if (room != null) lineage.spatial.rooms.Remove(room);
        else room = new DreamRoomExperience { x = key.X, z = key.Z };
        if (lineage.spatial.rooms.Count >= DreamRememberedRoomLimit) lineage.spatial.rooms.RemoveAt(0);
        lineage.spatial.rooms.Add(room);
        return room;
    }

    private static int DreamRoomVisits(DreamSpatialMemory memory, BackroomsTopology.Key room) =>
        FindDreamRoomExperience(memory, room)?.visits ?? 0;

    private void ObserveDreamCreatureEnvironment(DreamCreatureRuntime creature, BackroomsTopology.Key room, bool seesPlayer, float dt)
    {
        if (dreamCreatureState.paused) {
            creature.HasNavigationRoom = creature.HasObservedRoom = false;
            return;
        }
        if (!creature.HasNavigationRoom || !creature.NavigationRoom.Equals(room)) {
            DreamRoomExperience memory = RememberDreamRoom(creature.Lineage, room);
            // Spawn, reload, rebase and recovery relocation do not count as exploration.
            float moved = DreamCreatureFlatDistance(creature.LastPosition, creature.Agent.Position);
            if (creature.HasNavigationRoom && memory.visits == 0 && moved > .00001f && moved < .12f)
                creature.Agent.ReportNewRoomExplored();
            memory.visits = Math.Min(1000000, memory.visits + 1);
            creature.NavigationRoom = room;
            creature.HasNavigationRoom = true;
            MarkDirty();
        }
        if (!seesPlayer) { creature.HasObservedRoom = false; return; }
        BackroomsTopology.Key observed = DreamCreatureRoomAt(playerRoot.position);
        float playerDisplacement = DreamCreatureFlatDistance(creature.PreviousObservedPlayerPosition, playerRoot.position);
        if (creature.HasObservedRoom && playerDisplacement <= .25f + 12f * dt && !creature.ObservedRoom.Equals(observed)) {
            long dx = observed.X - creature.ObservedRoom.X, dz = observed.Z - creature.ObservedRoom.Z;
            if (Math.Abs(dx) + Math.Abs(dz) == 1) {
                int direction = dx > 0 ? BackroomsTopology.East : dx < 0 ? BackroomsTopology.West :
                    dz > 0 ? BackroomsTopology.North : BackroomsTopology.South;
                if (CanDreamCreatureTraverse(creature.ObservedRoom, direction, out BackroomsTopology.Key next) && next.Equals(observed)) {
                    DreamRoomExperience memory = RememberDreamRoom(creature.Lineage, creature.ObservedRoom);
                    memory.observedPlayerExits[direction] = Math.Min(1000000, memory.observedPlayerExits[direction] + 1);
                    MarkDirty();
                }
            }
        }
        creature.ObservedRoom = observed;
        creature.PreviousObservedPlayerPosition = playerRoot.position;
        creature.HasObservedRoom = true;
    }

    private bool TryPredictObservedPlayerExit(DreamCreatureLineage lineage, BackroomsTopology.Key from, out BackroomsTopology.Key next)
    {
        next = from;
        DreamRoomExperience memory = FindDreamRoomExperience(lineage.spatial, from);
        if (memory == null) return false;
        int total = 0, best = -1, count = 0;
        for (int direction = 0; direction < 4; direction++) {
            int observations = memory.observedPlayerExits[direction];
            total += observations;
            if (observations > count) { count = observations; best = direction; }
        }
        // Predict only after repeated directly observed exits, with evidence of a
        // preference. This is a learned habit estimate, never hidden-player tracking.
        return best >= 0 && count >= 3 && count >= total * .55f && CanDreamCreatureTraverse(from, best, out next);
    }
}
