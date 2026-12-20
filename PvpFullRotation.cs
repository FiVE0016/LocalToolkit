namespace LocalToolkit;

// Real CN PvP buttons, in order within each scheduling window. A button
// resolves to the game's live replacement before its target is selected.
// Common actions, party support, role slot and limits have separate passes.
internal static class PvpFullRotation
{
    internal static bool Enabled(bool rotation, bool full, bool match, uint zone, bool complete, bool duel = false) =>
        rotation && full && zone != 0 && (zone == PvpTargetPolicy.Den ? duel : match) && !complete;

    internal static ReadOnlySpan<uint> Buttons(uint job) => job switch
    {
        19 => [29069, 29065, 41431, 41430, 29067, 29062],
        21 => [29083, 29081, 29084, 29082, 29079, 29080],
        32 => [29092, 29094, 41438, 29091],
        37 => [29106, 29123, 29102, 41511, 29128],
        24 => [29228, 29229, 29226, 29223],
        28 => [29716, 29233, 29234, 29237, 29231],
        33 => [41503, 29245, 29253, 29244, 29242, 41506],
        40 => [29262, 29261, 29259, 29260, 29258, 29256],
        20 => [29484, 29481, 41448, 41509, 29482],
        22 => [29494, 29493, 29496, 29491, 29490],
        30 => [29513, 29511, 41451, 29507, 29505],
        34 => [29532, 29535, 29533, 29536, 29530],
        39 => [29550, 29549, 29547, 29546, 29545],
        41 => [39183, 39184, 39185, 39166, 39168, 39189],
        23 => [29399, 29395, 29393, 41464, 29391],
        31 => [29414, 29409, 29412, 41469, 29404, 29405, 29402],
        38 => [29428, 29430, 29421, 29422],
        25 => [29660, 29657, 41475, 41510, 29663, 29658, 29649, 29653],
        27 => [29673, 29678, 29667, 41483, 29671, 29669, 29664],
        35 => [41496, 41494, 29699, 41488, 41492, 29700, 41486],
        42 => [39209, 39782, 39210, 39213, 39198, 39204, 39191],
        _ => [],
    };

    internal static ReadOnlySpan<uint> Chain(uint job) => job switch
    {
        19 => [29058, 29059, 29060],
        21 => [29074, 29075, 29076],
        32 => [29085, 29086, 29087],
        37 => [29098, 29099, 29100, 29101],
        20 => [29475, 29476, 29477, 41444, 41445, 41446, 29478],
        22 => [29486, 29487, 29488, 41449],
        30 => [29500, 29501, 29502],
        34 => [29523, 29524, 29525],
        39 => [29538, 29539, 29540],
        41 => [39157, 39159, 39161, 39158, 39160, 39163],
        38 => [29416, 29417],
        _ => [],
    };

    internal static uint Step(uint job, uint previous, float timer)
    {
        var route = Chain(job);
        if (route.IsEmpty) return 0;
        if (job == 34) previous = previous switch { 29526 => 29523, 29527 => 29524, _ => previous };
        if (job == 38 && previous == 29418) previous = 29416;
        var index = float.IsFinite(timer) && timer > 0 ? route.IndexOf(previous) + 1 : 0;
        return route[index % route.Length];
    }

    internal static uint Parent(uint id) => id switch
    {
        29225 => 29224, 41501 => 41502, 29508 => 29507, 29246 or 29247 or 29248 => 29245, 29254 => 29253,
        41504 or 41505 => 41503, 41507 => 41506, 39212 => 39211, 29499 => 29497, 41467 => 29401, 41480 or 41481 => 29662,
        29516 => 29515, 41437 => 29097, 41508 => 29255, 29469 => 29130, 41458 or 29554 => 29553,
        29548 => 29547, 29267 => 29266, 39173 => 39166, 39216 => 39215,
        >= 39179 and <= 39182 => 39183,
        >= 43243 and <= 43257 or 43291 => PvpAbilityPolicy.RoleSlot,
        _ => id,
    };

    internal static bool Placeholder(uint id) => id is 29106 or 39183 or 41475 or 39204 or 39209 or 29245;
    internal static bool Retreat(uint id) => id is 29399 or 29494 or 29700 or 41507 or 29551;
    internal static bool Forward(uint id) => id is 41506 or 29550 or 29430 or 39210;
    internal static bool IsBasic(uint job, uint button) => button == PvpTargetPolicy.SingleTarget ||
        button != 0 && (button == PvpTargetPolicy.BasicAttack(job) || Chain(job).Contains(button));

    // Give the next framework tick one opportunity on a repeated normal key.
    // A single press, utility button or stale scan can never be swallowed.
    internal static bool Reserve(long now, long lastPress, long ready, long lastReservation) =>
        ready > 0 && now - ready is >= 0 and <= 350 && lastPress > 0 &&
        now - lastPress is >= 0 and <= 300 && now - lastReservation >= 400;

    internal static bool Movement(uint id, float distance, int hp, int targetHp, float facing, bool bound, int offset = 0)
    {
        if (!float.IsFinite(distance) || distance < 0 || hp <= 0 || targetHp <= 0 || bound && id != 29494)
            return false;
        if (Retreat(id)) return id is 41507 or 29551 ? hp <= 45 && distance <= 8 :
            distance <= 5 && (hp <= 65 || bound || id == 29399);
        if (Forward(id)) return facing >= .85f && hp >= 50 &&
            distance >= (id == 29430 ? 9 : 13) && distance <= (id == 29550 ? 20 : 25);
        if (hp <= 30 && targetHp > 20) return false;
        return id switch
        {
            29084 or 29493 or 29229 or 29667 or 29510 or 29707 => distance <= 5 || hp >= 45 || targetHp <= 30,
            29079 => hp >= 50 && (distance > 5 || hp >= 75),
            29660 => distance > 15 && distance <= PvpRadarRange.Search(25, offset) && hp >= 70 && targetHp <= 30,
            29261 => distance > 5 && hp >= 65 && targetHp <= 45,
            29513 => distance is > 5 and <= 20 && hp >= 50,
            29532 => hp >= 45,
            _ => distance > 5 && (hp >= 45 || targetHp <= 30),
        };
    }

    // Self-centred damage needs a contact inside the real circle. Buffs and
    // recovery actions have separate health, distance or status gates.
    internal static bool Utility(uint id, int hp, int targetHp, int enemies, float edge,
        ReadOnlySpan<uint> self, ReadOnlySpan<uint> target) => id switch
    {
        29067 => !self.Contains(3026u) && (hp <= 80 || enemies >= 2),
        29082 => edge <= 8 && !self.Contains(1992u),
        29080 => hp >= 35,
        29091 => hp >= 45 || self.Contains(3039u),
        29094 => edge <= 10,
        29095 => edge <= 10,
        29482 => hp <= 85, 29483 => hp <= 65 || edge <= 6,
        29533 => hp <= 80 || enemies >= 2,
        29507 => !self.Contains(1317u),
        29512 => hp <= 55,
        29514 => enemies >= 2 && edge <= 5,
        29504 => enemies >= 2,
        29414 => !self.Contains(3158u),
        29234 => target.Contains(3089u) || target.Contains(3090u),
        29237 => hp < 85 || enemies >= 2,
        39185 => hp <= 70 && enemies > 0,
        39189 => enemies > 0,
        39213 => edge <= 25,
        43244 => hp <= 60, 43247 => edge <= 15,
        43245 => targetHp <= 15 || target.Contains(3054u) || target.Contains(3673u),
        43248 => targetHp <= 35, 43251 => targetHp <= 30,
        _ => true,
    };
}
