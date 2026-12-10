namespace DCMS.Domain.Common;

// FDI two-digit tooth numbering used by the examination form: permanent teeth 11-48, primary teeth 51-85.
public static class DentalChart
{
    // Tooth surfaces: occlusal, buccal, lingual, mesial, distal.
    public static readonly string[] Surfaces = ["O", "B", "L", "M", "D"];

    public static bool IsTooth(int tooth) =>
        tooth / 10 is >= 1 and <= 4 && tooth % 10 is >= 1 and <= 8
        || tooth / 10 is >= 5 and <= 8 && tooth % 10 is >= 1 and <= 5;

    // Surfaces belong to a tooth: at most five, each once.
    public static bool SurfacesValid(int? tooth, IReadOnlyCollection<string>? surfaces) =>
        surfaces is not { Count: > 0 }
        || tooth != null && surfaces.Count <= 5 && surfaces.Distinct().Count() == surfaces.Count && surfaces.All(Surfaces.Contains);
}
