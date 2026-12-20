namespace LocalToolkit;

internal sealed unsafe partial class PvpCombatModule
{
    internal string TacticalStatus => Awareness is { Active: true } a
        ? $"25 米内敌方 {a.Enemies} 人、友方 {a.Allies} 人　30 米内锁定你 {a.Targeting} 人　近 1.2 秒命中你 {a.Attackers} 人"
            + (stats?.Execution.Attempts > 0 ? "　" + stats.ExecutionText : "")
        : "开启 PvP 自动循环并进入正式对局后开始观察。";

    private bool ShouldAvoidEngage => Preferences.Current.PvpRetreat && Awareness.Active && Awareness.Retreat;

    private bool HasBurstTarget(Field f, bool opening)
    {
        if (!Awareness.Active || ShouldAvoidEngage || f.Nearest == null) return false;
        var cfg = Preferences.Current;
        var prefer = f.SelectedEnemy != null && Edge(f.Player, f.SelectedEnemy) <= 25 &&
            (!cfg.PvpAvoidGuarded || !HasActiveGuard(f.SelectedEnemy));
        foreach (var target in Awareness.Contacts)
        {
            if (!target.Enemy || prefer && target.Id != (uint)f.Visible ||
                target.X * target.X + target.Z * target.Z > 25 * 25) continue;
            if (opening && (target.Focus < 2 || target.Hp > 50)) continue;
            if (PvpTacticalPolicy.Opportunity(Awareness.Exposed(target.Id),
                    cfg.PvpFocusFire ? target.Focus : 0, target.Hp, target.Guarding)) return true;
        }
        return false;
    }
}
