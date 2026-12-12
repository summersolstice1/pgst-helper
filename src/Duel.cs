namespace Pgst;

public record CupOdds(int Total, int Wins, int Losses, int Draws, int BonusWins, int Sum)
{
    // 同一盘的分母一致。先避免输局，再争取胜利、避免重赛，最后看超醉与平均度数。
    public (int, int, int, int, int) Priority => (Losses, -Wins, Draws, -BonusWins, Sum);
}

public static class Duel
{
    // 按原杯编号枚举洗牌，保留相同度数的多重性。查验只筛掉不符合揭示位置的排列。
    public static CupOdds[] Evaluate(int[] drinks, int?[] revealed, int myRoom, int famRoom)
    {
        CupOdds[] result = Enumerable.Repeat(new CupOdds(0, 0, 0, 0, 0, 0), 3).ToArray();
        for (int left = 0; left < 3; left++)
        for (int middle = 0; middle < 3; middle++)
        {
            if (left == middle) continue;
            int[] board = [drinks[left], drinks[middle], drinks[3 - left - middle]];
            if (revealed.Where((value, i) => value.HasValue && board[i] != value).Any()) continue;

            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                if (i == j) continue;
                bool mine = board[i] >= myRoom;
                bool fam = board[j] >= famRoom;
                var old = result[i];
                result[i] = new CupOdds(old.Total + 1,
                    old.Wins + (!mine && fam ? 1 : 0),
                    old.Losses + (mine && !fam ? 1 : 0),
                    old.Draws + (mine && fam ? 1 : 0),
                    old.BonusWins + (!mine && board[j] >= famRoom + 10 ? 1 : 0),
                    old.Sum + board[i]);
            }
        }
        return result;
    }
}
