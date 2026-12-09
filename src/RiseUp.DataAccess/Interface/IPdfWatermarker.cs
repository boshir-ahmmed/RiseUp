namespace RiseUp.Entities.Abstractions;
public interface IPdfWatermarker
{
    Stream Apply(Stream input, string viewer, DateTime accessedAtUtc);
}
