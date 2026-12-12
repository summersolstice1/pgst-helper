namespace Pgst;

public static class DuelTests
{
    public static void Run()
    {
        static void Check(bool ok, string test)
        {
            if (!ok) throw new Exception("对局计算失败 · " + test);
        }

        int?[] blind = [null, null, null];
        var same = Duel.Evaluate([5, 5, 1], blind, 5, 5);
        Check(same.All(r => r == new CupOdds(12, 4, 4, 4, 0, 44)), "重复度数与同时出局");
        var low = Duel.Evaluate([5, 5, 1], [1, null, null], 5, 5);
        Check(low[0].Wins == low[0].Total && low.MinBy(r => r.Priority) == low[0], "查验低杯");
        var high = Duel.Evaluate([5, 5, 1], [null, 5, null], 5, 8);
        Check(high[0].Losses * 2 == high[0].Total && high[0] == high[2]
            && high[1].Losses == high[1].Total, "查验高杯");
        var mixed = Duel.Evaluate([-3, 1, 14], [-3, 1, null], 1, 4);
        Check(mixed[0] == new CupOdds(2, 1, 0, 0, 1, -6) && mixed[1].BonusWins == 0, "水、超醉边界与平局");
        Check(Duel.Evaluate([1, 14, 14], blind, 1, 4).All(r => r.BonusWins == 0), "未获胜不能奖励");
        Check(Duel.Evaluate([1, 13, 13], blind, 2, 4).All(r => r.BonusWins == 0), "少一点未达超醉");
        Check(Duel.Evaluate([5, 5, 1], [1, 1, null], 1, 4).All(r => r.Total == 0), "无效查验");
    }
}
