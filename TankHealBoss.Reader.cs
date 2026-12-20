using System.Linq.Expressions;
using System.Reflection;

namespace LocalToolkit;

internal sealed partial class TankHealBoss
{
    private sealed class Reader
    {
        private readonly Func<ulong, bool?> hold;
        private readonly Func<object, int, (ulong Id, uint Job, float Doom)> member;
        private readonly Func<object, int, (DateTime Now, DateTime Mechanic, Array Buffs)> restrictions;
        private readonly Func<Array, int, (uint Id, DateTime Expires)> status;
        private readonly uint[] unrelated;

        // Bind once per BossMod load. No type lookups, boxing or snapshots of the
        // whole party in the heal loop. Only inspect statuses when lifting a block.
        internal Reader(Type healer, Func<ulong, bool?> hold)
        {
            this.hold = hold;
            var instance = Expression.Parameter(typeof(object));
            var slot = Expression.Parameter(typeof(int));
            var module = Expression.Convert(instance, healer);
            var world = Expression.Property(module, "World");
            var party = Expression.Field(world, "Party");
            var actor = Expression.Property(party, "Item", slot);
            var health = Expression.Field(module, "Health");
            var state = Expression.ArrayIndex(Expression.Field(health, "PartyMemberStates"), slot);
            var data = Expression.New(typeof((ulong, uint, float)).GetConstructors().Single(),
                Expression.Field(actor, "InstanceID"), Expression.Convert(Expression.Field(actor, "Class"), typeof(uint)),
                Expression.Field(state, "DoomRemaining"));
            member = Expression.Lambda<Func<object, int, (ulong, uint, float)>>(
                Expression.Condition(Expression.ReferenceEqual(actor, Expression.Constant(null, actor.Type)),
                    Expression.Default(data.Type), data), instance, slot).Compile();

            var buffs = Expression.Field(actor, "Statuses");
            var deadline = Expression.Variable(typeof(DateTime));
            var noHeal = Expression.Call(Expression.Property(module, "Hints"), "HasNoHeal", null, slot, deadline);
            restrictions = Expression.Lambda<Func<object, int, (DateTime, DateTime, Array)>>(
                Expression.Block([deadline], noHeal, Expression.New(typeof((DateTime, DateTime, Array)).GetConstructors().Single(),
                    Expression.Property(world, "CurrentTime"), deadline, buffs)), instance, slot).Compile();

            var array = Expression.Parameter(typeof(Array));
            var item = Expression.ArrayIndex(Expression.Convert(array, buffs.Type), slot);
            status = Expression.Lambda<Func<Array, int, (uint, DateTime)>>(
                Expression.New(typeof((uint, DateTime)).GetConstructors().Single(),
                    Expression.Property(item, "ID"), Expression.Property(item, "ExpireAt")), array, slot).Compile();
            var all = (uint[])health.Type.GetField("NoHealBuffs", BindingFlags.NonPublic | BindingFlags.Static)!
                .GetValue(null)!;
            unrelated = all.Where(x => x is not (409 or 810 or 811 or 3255 or 1836)).ToArray();
        }

        internal float Apply(float original, object module, int slot)
        {
            var candidate = member(module, slot);
            // Avoid a game-object lookup on every other party member every frame.
            if (candidate.Id == 0 || candidate.Job is not (21 or 32 or 37) || candidate.Doom > 0) return original;
            var decision = hold(candidate.Id);
            if (decision == null) return original;
            if (decision.Value) return float.MaxValue;
            if (original < 1.5f) return original;

            // NoHealStatusRemaining is a maximum. A shorter overlapping no-heal
            // mechanic or a non-managed buff must survive an early release.
            var (now, until, buffs) = restrictions(module, slot);
            for (var i = 0; i < buffs.Length; i++)
            {
                var buff = status(buffs, i);
                if (buff.Id != 0 && buff.Expires > until && unrelated.Contains(buff.Id)) until = buff.Expires;
            }
            return Math.Clamp((float)(until - now).TotalSeconds, 0f, original);
        }
    }
}
