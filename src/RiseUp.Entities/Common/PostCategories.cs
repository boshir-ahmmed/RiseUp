namespace RiseUp.Entities.Common;

public static class PostCategories
{
    public static bool CanPublish(this PostCategory category, bool investor) => category == PostCategory.Reel ||
        (investor ? category is PostCategory.InvestmentThesis or PostCategory.FounderRequests or PostCategory.PortfolioNews or PostCategory.FounderAdvice or PostCategory.OfficeHours
                  : category is PostCategory.Announcements or PostCategory.Milestones or PostCategory.Products or PostCategory.Achievements or PostCategory.Funding or PostCategory.Hiring);

    public static string Label(this PostCategory category) => category switch
    {
        PostCategory.InvestmentThesis => "Investment thesis",
        PostCategory.FounderRequests => "Requests for startups",
        PostCategory.PortfolioNews => "Portfolio news",
        PostCategory.FounderAdvice => "Founder advice",
        PostCategory.OfficeHours => "Office hours",
        _ => category.ToString()
    };
}
