namespace RiseUp.Entities.Common;

public static class StageLabels
{
    public static string Label(this FundingStage stage) => stage switch
    {
        FundingStage.PreSeed => "Pre-seed", FundingStage.SeriesA => "Series A",
        FundingStage.SeriesB => "Series B", _ => stage.ToString()
    };

    public static string Label(this ProductStage stage) => stage switch
    {
        ProductStage.Mvp => "MVP", ProductStage.EarlyRevenue => "Early revenue", _ => stage.ToString()
    };
}
