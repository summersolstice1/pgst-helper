using System.IO;

namespace Pgst;

// 只从归属类的注册属性取位置。找不到字段时返回 0，调用方按功能停用。
internal sealed class GameLayout
{
    internal const string Engine = "UGameEngine", Viewport = "UGameViewportClient",
        Instance = "UGameInstance", World = "UWorld", Progress = "UBCS_PlayerProgressSubsystem",
        Search = "UBCS_SearchModeSubsystem", Battle = "UBCS_MainGameSubsystem",
        Player = "ABCS_Drinker_Player", Bartender = "ABCS_Drinker_Bartender",
        Status = "UBCS_DrinkerStatusComponent", Board = "ABCS_Board", Holder = "ABCS_GlassPlacementHandler",
        Glass = "ABCS_Glass", Drink = "UBCS_DrinkDataAsset", Scene = "USceneComponent";
    const int Int = 3, ObjectPtr = 0x52, Object = 0xe, Array = 0x16, Struct = 0x19, Name = 0x14;
    public GameMetadata Metadata { get; }
    public readonly int ViewportOffset, WorldOffset, InstanceOffset, OwningInstance;
    public readonly int Level, XP, MaxLives, MaxHand, SearchPlayer, MaxSearches;
    public readonly int SelfActor, FamActor, DrinkerStatus, Turn;
    public readonly int Table, GlassHolder, Glasses, Root, DrinkData, Alcohol, Parent, Socket, Location;
    readonly Dictionary<Stat, int> offsets;
    public int Offset(Stat stat) => offsets.GetValueOrDefault(stat);
    public bool SupportsDuel { get; }
    public bool SupportsCups { get; }
    public int SupportedCount => offsets.Values.Count(v => v != 0);

    public GameLayout(Stream stream)
    {
        var m = Metadata = new GameMetadata(stream, "UEngine", Engine, Viewport, World, Instance, Progress,
            Search, Battle, "ABCS_Drinker", Player, Bartender, Status, Board, Holder, Glass, Drink, "AActor", Scene);
        ViewportOffset = m.Field("UEngine", "GameViewport", ObjectPtr);
        WorldOffset = m.Field(Viewport, "World", ObjectPtr);
        InstanceOffset = m.Field(Viewport, "GameInstance", ObjectPtr);
        OwningInstance = m.Field(World, "OwningGameInstance", ObjectPtr);
        if (m.Class(Engine) == 0 || m.Class(Instance) == 0 || ViewportOffset == 0 || WorldOffset == 0 ||
            InstanceOffset == 0 || OwningInstance == 0 || WorldOffset == InstanceOffset)
            throw new IOException("无法确认当前游戏的引擎和场景结构，已停止实时连接。");

        Level = m.Field(Progress, "CurrentPlayerLevel", Int);
        XP = m.Field(Progress, "CurrentTotalXP", Int);
        MaxLives = m.Field(Progress, "CurrentMaxLP", Int);
        MaxHand = m.Field(Progress, "BaseHandLimit", Int);
        SearchPlayer = m.Field(Search, "SearchModePlayer", Object);
        MaxSearches = m.Field(Search, "MaxSearchCount", Int);
        SelfActor = m.Field(Battle, "Player", ObjectPtr);
        FamActor = m.Field(Battle, "Bartender", ObjectPtr);
        DrinkerStatus = m.Field("ABCS_Drinker", "DrinkerStatus", ObjectPtr);
        Turn = m.Field(Battle, "CurrentTurn", Int);
        int current = m.Field(Status, "AlcoholCurrent", Int);
        int limit = m.Field(Status, "AlcoholMax", Int);
        SupportsDuel = SelfActor != 0 && FamActor != 0 && SelfActor != FamActor && DrinkerStatus != 0 &&
                       m.Class(Player) != 0 && m.Class(Bartender) != 0 && Turn != 0 &&
                       current != 0 && limit != 0 && current != limit;
        Table = m.Field(Battle, "Board", ObjectPtr);
        GlassHolder = m.Field(Battle, "GlassPlacementHandler", ObjectPtr);
        Glasses = m.Field(Holder, "GlassesOnBoard", Array);
        Root = m.Field("AActor", "RootComponent", ObjectPtr);
        Parent = m.Field(Scene, "AttachParent", ObjectPtr);
        Socket = m.Field(Scene, "AttachSocketName", Name);
        Location = m.Field(Scene, "RelativeLocation", Struct);
        DrinkData = m.Field(Glass, "DrinkData", ObjectPtr);
        Alcohol = m.Field(Drink, "Alcohol", Int);
        SupportsCups = SupportsDuel && m.Class(Board) != 0 && Table != 0 && GlassHolder != 0 &&
                       Glasses != 0 && Root != 0 && DrinkData != 0 && Alcohol != 0 &&
                       Parent != 0 && Socket != 0 && Location != 0;

        bool progress = Level != 0 && XP != 0 && Level != XP;
        offsets = new()
        {
            [Stat.Coins] = progress ? m.Field(Progress, "CurrentCoins", Int) : 0,
            [Stat.Lives] = progress && MaxLives != 0 ? m.Field(Progress, "CurrentLP", Int) : 0,
            [Stat.Hand] = progress && MaxHand != 0 ? m.Field(Progress, "InitialActiveTrickCount", Int) : 0,
            [Stat.Searches] = SearchPlayer != 0 && MaxSearches != 0 ? m.Field(Search, "CurrentCanSearchCount", Int) : 0,
            [Stat.Self] = SupportsDuel ? current : 0,
            [Stat.Fam] = SupportsDuel ? current : 0,
            [Stat.Limit] = SupportsDuel ? limit : 0
        };
        if (SupportedCount == 0) throw new IOException("未识别到可用的实时字段，存档与手动对局仍可独立使用。");
    }
}
