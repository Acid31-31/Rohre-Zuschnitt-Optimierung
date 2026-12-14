using System.Collections.Concurrent;
using System.Globalization;
using RohreZuschnittOptimierung.Models;

namespace RohreZuschnittOptimierung.Services;

public static class PipeStockCatalog
{
  private static readonly ConcurrentDictionary<string, PipeProfileDefinition> CustomProfiles =
    new(StringComparer.OrdinalIgnoreCase);

  public static IReadOnlyList<PipeProfileDefinition> All { get; } = BuildCatalog();

  public static PipeProfileDefinition? TryGet(string profileId)
  {
    if (string.IsNullOrWhiteSpace(profileId))
      return null;

    var fromCatalog = All.FirstOrDefault(profile =>
      string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase));
    if (fromCatalog is not null)
      return fromCatalog;

    if (CustomProfiles.TryGetValue(profileId, out var custom))
      return custom;

    return TryReconstructFromId(profileId);
  }

  public static IEnumerable<PipeProfileDefinition> GetByKind(PipeProfileKind kind) =>
    All.Where(profile => profile.Kind == kind)
      .OrderBy(profile =>
      {
        if (!TryParseCatalogSize(profile, out var primary, out var secondary, out var thickness))
          return (double.MaxValue, double.MaxValue, double.MaxValue, profile.Dimensions);

        return (primary, secondary, thickness, profile.Dimensions);
      });

  /// <summary>
  /// Katalogmaß oder Sonderformat (frei eingegebene Maße). Bestehende Katalog-IDs werden bevorzugt.
  /// </summary>
  public static PipeProfileDefinition GetOrCreate(
    PipeProfileKind kind,
    double primaryMm,
    double? secondaryMm,
    double thicknessMm)
  {
    if (primaryMm <= 0)
      throw new ArgumentOutOfRangeException(nameof(primaryMm));

    var matched = TryMatch(kind, primaryMm, secondaryMm, thicknessMm, toleranceMm: 0.05);
    if (matched is not null)
      return matched;

    var id = BuildId(kind, primaryMm, secondaryMm, thicknessMm);
    var existing = TryGet(id);
    if (existing is not null)
      return existing;

    var dimensions = FormatDimensions(kind, primaryMm, secondaryMm, thicknessMm);
    var profile = Create(kind, id, dimensions);
    CustomProfiles[id] = profile;
    return profile;
  }

  public static IEnumerable<double> GetRectWidths() =>
    GetByKind(PipeProfileKind.Rectangular)
      .Select(ParseRectSize)
      .Where(size => size is not null)
      .Select(size => size!.Value.Width)
      .Distinct()
      .OrderBy(value => value);

  public static IEnumerable<double> GetRectHeightsForWidth(double widthMm) =>
    GetByKind(PipeProfileKind.Rectangular)
      .Select(profile => (Profile: profile, Size: ParseRectSize(profile)))
      .Where(entry => entry.Size is not null && Math.Abs(entry.Size.Value.Width - widthMm) < 0.01)
      .Select(entry => entry.Size!.Value.Height)
      .Distinct()
      .OrderBy(value => value);

  public static PipeProfileDefinition? TryGetRect(double widthMm, double heightMm) =>
    GetByKind(PipeProfileKind.Rectangular)
      .FirstOrDefault(profile =>
      {
        var size = ParseRectSize(profile);
        return size is not null
               && Math.Abs(size.Value.Width - widthMm) < 0.01
               && Math.Abs(size.Value.Height - heightMm) < 0.01;
      });

  public static PipeProfileDefinition? TryMatch(
    PipeProfileKind kind,
    double primaryMm,
    double? secondaryMm,
    double thicknessMm,
    double toleranceMm = 0.15)
  {
    foreach (var profile in GetByKind(kind))
    {
      if (!TryParseCatalogSize(profile, out var a, out var b, out var thickness))
        continue;

      if (kind == PipeProfileKind.RoundBar)
      {
        if (Math.Abs(a - primaryMm) <= toleranceMm)
          return profile;
        continue;
      }

      if (Math.Abs(thickness - thicknessMm) > toleranceMm)
        continue;

      if (kind == PipeProfileKind.Round)
      {
        if (Math.Abs(a - primaryMm) <= toleranceMm)
          return profile;
        continue;
      }

      var second = secondaryMm ?? primaryMm;
      var direct = Math.Abs(a - primaryMm) <= toleranceMm && Math.Abs(b - second) <= toleranceMm;
      var swapped = Math.Abs(a - second) <= toleranceMm && Math.Abs(b - primaryMm) <= toleranceMm;
      if (direct || swapped)
        return profile;
    }

    return null;
  }

  public static bool TryParseCatalogSize(
    PipeProfileDefinition profile,
    out double primaryMm,
    out double secondaryMm,
    out double thicknessMm)
  {
    primaryMm = 0;
    secondaryMm = 0;
    thicknessMm = 0;

    var key = profile.Id;
    var dash = key.IndexOf('-');
    if (dash >= 0 && dash < key.Length - 1)
      key = key[(dash + 1)..];

    var parts = key.Split('x', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    if (parts.Length < 1)
      return false;

    if (!TryParseInvariant(parts[0], out primaryMm))
      return false;

    if (profile.Kind == PipeProfileKind.RoundBar)
    {
      secondaryMm = primaryMm;
      thicknessMm = 0;
      return true;
    }

    if (parts.Length < 2)
      return false;

    if (profile.Kind == PipeProfileKind.Round)
    {
      if (!TryParseInvariant(parts[1], out thicknessMm))
        return false;
      secondaryMm = primaryMm;
      return true;
    }

    if (parts.Length < 3)
      return false;

    if (!TryParseInvariant(parts[1], out secondaryMm))
      return false;

    if (!TryParseInvariant(parts[2], out thicknessMm))
      return false;

    return true;
  }

  private static bool TryParseInvariant(string raw, out double value) =>
    double.TryParse(
      raw.Replace(',', '.'),
      System.Globalization.NumberStyles.Float,
      System.Globalization.CultureInfo.InvariantCulture,
      out value);

  private static (double Width, double Height)? ParseRectSize(PipeProfileDefinition profile)
  {
    var key = profile.Id;
    if (key.StartsWith("P-", StringComparison.OrdinalIgnoreCase))
      key = key[2..];

    var parts = key.Split('x');
    if (parts.Length < 2)
      return null;

    if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
          System.Globalization.CultureInfo.InvariantCulture, out var width))
      return null;

    if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float,
          System.Globalization.CultureInfo.InvariantCulture, out var height))
      return null;

    return (width, height);
  }

  private static PipeProfileDefinition? TryReconstructFromId(string profileId)
  {
    if (!TryParseIdKind(profileId, out var kind))
      return null;

    var probe = Create(kind, profileId, profileId);
    if (!TryParseCatalogSize(probe, out var primary, out var secondary, out var thickness))
      return null;

    var dimensions = FormatDimensions(kind, primary, secondary, thickness);
    var profile = Create(kind, BuildId(kind, primary, secondary, thickness), dimensions);
    CustomProfiles[profile.Id] = profile;
    return profile;
  }

  private static bool TryParseIdKind(string profileId, out PipeProfileKind kind)
  {
    kind = default;
    if (string.IsNullOrWhiteSpace(profileId) || profileId.Length < 3 || profileId[1] != '-')
      return false;

    kind = char.ToUpperInvariant(profileId[0]) switch
    {
      'R' => PipeProfileKind.Round,
      'Q' => PipeProfileKind.Square,
      'P' => PipeProfileKind.Rectangular,
      'C' => PipeProfileKind.CProfile,
      'U' => PipeProfileKind.UProfile,
      'T' => PipeProfileKind.TProfile,
      'B' => PipeProfileKind.RoundBar,
      _ => (PipeProfileKind)(-1)
    };
    return (int)kind >= 0;
  }

  private static string BuildId(
    PipeProfileKind kind,
    double primaryMm,
    double? secondaryMm,
    double thicknessMm)
  {
    var a = FormatIdNumber(primaryMm);
    return kind switch
    {
      PipeProfileKind.RoundBar => $"B-{a}",
      PipeProfileKind.Round => $"R-{a}x{FormatIdNumber(thicknessMm)}",
      PipeProfileKind.Square => $"Q-{a}x{a}x{FormatIdNumber(thicknessMm)}",
      PipeProfileKind.Rectangular =>
        $"P-{a}x{FormatIdNumber(secondaryMm ?? primaryMm)}x{FormatIdNumber(thicknessMm)}",
      PipeProfileKind.CProfile =>
        $"C-{a}x{FormatIdNumber(secondaryMm ?? primaryMm)}x{FormatIdNumber(thicknessMm)}",
      PipeProfileKind.UProfile =>
        $"U-{a}x{FormatIdNumber(secondaryMm ?? primaryMm)}x{FormatIdNumber(thicknessMm)}",
      PipeProfileKind.TProfile =>
        $"T-{a}x{FormatIdNumber(secondaryMm ?? primaryMm)}x{FormatIdNumber(thicknessMm)}",
      _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
  }

  private static string FormatDimensions(
    PipeProfileKind kind,
    double primaryMm,
    double? secondaryMm,
    double thicknessMm)
  {
    var a = FormatDisplayNumber(primaryMm);
    return kind switch
    {
      PipeProfileKind.RoundBar => $"Ø {a}",
      PipeProfileKind.Round => $"Ø {a} × {FormatDisplayNumber(thicknessMm)}",
      PipeProfileKind.Square => $"{a} × {a} × {FormatDisplayNumber(thicknessMm)}",
      _ =>
        $"{a} × {FormatDisplayNumber(secondaryMm ?? primaryMm)} × {FormatDisplayNumber(thicknessMm)}"
    };
  }

  private static string FormatIdNumber(double value)
  {
    if (Math.Abs(value - Math.Round(value)) < 0.0001)
      return ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
    return value.ToString("0.###", CultureInfo.InvariantCulture);
  }

  private static string FormatDisplayNumber(double value)
  {
    if (Math.Abs(value - Math.Round(value)) < 0.0001)
      return ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
    return value.ToString("0.###", CultureInfo.InvariantCulture).Replace('.', ',');
  }

  private static List<PipeProfileDefinition> BuildCatalog()
  {
    var list = new List<PipeProfileDefinition>();

    // Rundrohr – metrisch und Zollreihe (EN/DIN)
    AddRound(list, "10x1", "Ø 10 × 1");
    AddRound(list, "10x1.5", "Ø 10 × 1,5");
    AddRound(list, "12x1", "Ø 12 × 1");
    AddRound(list, "12x1.5", "Ø 12 × 1,5");
    AddRound(list, "12x2", "Ø 12 × 2");
    AddRound(list, "14x1.5", "Ø 14 × 1,5");
    AddRound(list, "15x1.5", "Ø 15 × 1,5");
    AddRound(list, "16x1.5", "Ø 16 × 1,5");
    AddRound(list, "16x2", "Ø 16 × 2");
    AddRound(list, "18x1.5", "Ø 18 × 1,5");
    AddRound(list, "18x2", "Ø 18 × 2");
    AddRound(list, "20x1.5", "Ø 20 × 1,5");
    AddRound(list, "20x2", "Ø 20 × 2");
    AddRound(list, "20x2.5", "Ø 20 × 2,5");
    AddRound(list, "21.3x2", "Ø 21,3 × 2");
    AddRound(list, "21.3x2.6", "Ø 21,3 × 2,6");
    AddRound(list, "22x2", "Ø 22 × 2");
    AddRound(list, "25x1.5", "Ø 25 × 1,5");
    AddRound(list, "25x2", "Ø 25 × 2");
    AddRound(list, "25x2.5", "Ø 25 × 2,5");
    AddRound(list, "25x3", "Ø 25 × 3");
    AddRound(list, "26.9x2", "Ø 26,9 × 2");
    AddRound(list, "26.9x2.6", "Ø 26,9 × 2,6");
    AddRound(list, "28x2", "Ø 28 × 2");
    AddRound(list, "30x2", "Ø 30 × 2");
    AddRound(list, "30x2.5", "Ø 30 × 2,5");
    AddRound(list, "30x3", "Ø 30 × 3");
    AddRound(list, "32x2", "Ø 32 × 2");
    AddRound(list, "33.7x2", "Ø 33,7 × 2");
    AddRound(list, "33.7x2.6", "Ø 33,7 × 2,6");
    AddRound(list, "33.7x3.2", "Ø 33,7 × 3,2");
    AddRound(list, "35x2", "Ø 35 × 2");
    AddRound(list, "35x3", "Ø 35 × 3");
    AddRound(list, "38x2", "Ø 38 × 2");
    AddRound(list, "38x2.5", "Ø 38 × 2,5");
    AddRound(list, "38x3", "Ø 38 × 3");
    AddRound(list, "40x2", "Ø 40 × 2");
    AddRound(list, "40x2.5", "Ø 40 × 2,5");
    AddRound(list, "40x3", "Ø 40 × 3");
    AddRound(list, "42.4x2", "Ø 42,4 × 2");
    AddRound(list, "42.4x2.6", "Ø 42,4 × 2,6");
    AddRound(list, "42.4x3.2", "Ø 42,4 × 3,2");
    AddRound(list, "44.5x2.6", "Ø 44,5 × 2,6");
    AddRound(list, "45x2", "Ø 45 × 2");
    AddRound(list, "45x3", "Ø 45 × 3");
    AddRound(list, "48.3x2.3", "Ø 48,3 × 2,3");
    AddRound(list, "48.3x2.6", "Ø 48,3 × 2,6");
    AddRound(list, "48.3x3.2", "Ø 48,3 × 3,2");
    AddRound(list, "50x2", "Ø 50 × 2");
    AddRound(list, "50x2.5", "Ø 50 × 2,5");
    AddRound(list, "50x3", "Ø 50 × 3");
    AddRound(list, "50x4", "Ø 50 × 4");
    AddRound(list, "54x2", "Ø 54 × 2");
    AddRound(list, "54x3", "Ø 54 × 3");
    AddRound(list, "57x3", "Ø 57 × 3");
    AddRound(list, "60x2", "Ø 60 × 2");
    AddRound(list, "60x3", "Ø 60 × 3");
    AddRound(list, "60x4", "Ø 60 × 4");
    AddRound(list, "60.3x2.3", "Ø 60,3 × 2,3");
    AddRound(list, "60.3x2.9", "Ø 60,3 × 2,9");
    AddRound(list, "60.3x3", "Ø 60,3 × 3");
    AddRound(list, "60.3x3.6", "Ø 60,3 × 3,6");
    AddRound(list, "63.5x3", "Ø 63,5 × 3");
    AddRound(list, "70x3", "Ø 70 × 3");
    AddRound(list, "70x3.2", "Ø 70 × 3,2");
    AddRound(list, "73x3", "Ø 73 × 3");
    AddRound(list, "76.1x2.3", "Ø 76,1 × 2,3");
    AddRound(list, "76.1x2.9", "Ø 76,1 × 2,9");
    AddRound(list, "76.1x3", "Ø 76,1 × 3");
    AddRound(list, "76.1x3.2", "Ø 76,1 × 3,2");
    AddRound(list, "76.1x3.6", "Ø 76,1 × 3,6");
    AddRound(list, "80x3", "Ø 80 × 3");
    AddRound(list, "80x4", "Ø 80 × 4");
    AddRound(list, "83x3.2", "Ø 83 × 3,2");
    AddRound(list, "88.9x2.9", "Ø 88,9 × 2,9");
    AddRound(list, "88.9x3.2", "Ø 88,9 × 3,2");
    AddRound(list, "88.9x4", "Ø 88,9 × 4");
    AddRound(list, "88.9x4.5", "Ø 88,9 × 4,5");
    AddRound(list, "100x3", "Ø 100 × 3");
    AddRound(list, "100x4", "Ø 100 × 4");
    AddRound(list, "100x5", "Ø 100 × 5");
    AddRound(list, "101.6x3.2", "Ø 101,6 × 3,2");
    AddRound(list, "101.6x3.6", "Ø 101,6 × 3,6");
    AddRound(list, "101.6x4", "Ø 101,6 × 4");
    AddRound(list, "108x3.6", "Ø 108 × 3,6");
    AddRound(list, "108x4", "Ø 108 × 4");
    AddRound(list, "114.3x3.2", "Ø 114,3 × 3,2");
    AddRound(list, "114.3x3.6", "Ø 114,3 × 3,6");
    AddRound(list, "114.3x4", "Ø 114,3 × 4");
    AddRound(list, "114.3x4.5", "Ø 114,3 × 4,5");
    AddRound(list, "127x4", "Ø 127 × 4");
    AddRound(list, "133x4", "Ø 133 × 4");
    AddRound(list, "139.7x4", "Ø 139,7 × 4");
    AddRound(list, "139.7x4.5", "Ø 139,7 × 4,5");
    AddRound(list, "139.7x5", "Ø 139,7 × 5");
    AddRound(list, "152.4x4.5", "Ø 152,4 × 4,5");
    AddRound(list, "159x4.5", "Ø 159 × 4,5");
    AddRound(list, "168.3x4.5", "Ø 168,3 × 4,5");
    AddRound(list, "168.3x5", "Ø 168,3 × 5");
    AddRound(list, "168.3x6.3", "Ø 168,3 × 6,3");
    AddRound(list, "177.8x5", "Ø 177,8 × 5");
    AddRound(list, "193.7x5.4", "Ø 193,7 × 5,4");
    AddRound(list, "219.1x5", "Ø 219,1 × 5");
    AddRound(list, "219.1x6", "Ø 219,1 × 6");
    AddRound(list, "219.1x6.3", "Ø 219,1 × 6,3");
    AddRound(list, "244.5x6.3", "Ø 244,5 × 6,3");
    AddRound(list, "273x6.3", "Ø 273 × 6,3");

    // Vierkantrohr
    AddSquare(list, "15x15x1.5", "15 × 15 × 1,5");
    AddSquare(list, "15x15x2", "15 × 15 × 2");
    AddSquare(list, "20x20x1.5", "20 × 20 × 1,5");
    AddSquare(list, "20x20x2", "20 × 20 × 2");
    AddSquare(list, "20x20x2.5", "20 × 20 × 2,5");
    AddSquare(list, "20x20x3", "20 × 20 × 3");
    AddSquare(list, "25x25x1.5", "25 × 25 × 1,5");
    AddSquare(list, "25x25x2", "25 × 25 × 2");
    AddSquare(list, "25x25x2.5", "25 × 25 × 2,5");
    AddSquare(list, "25x25x3", "25 × 25 × 3");
    AddSquare(list, "30x30x1.5", "30 × 30 × 1,5");
    AddSquare(list, "30x30x2", "30 × 30 × 2");
    AddSquare(list, "30x30x2.5", "30 × 30 × 2,5");
    AddSquare(list, "30x30x3", "30 × 30 × 3");
    AddSquare(list, "30x30x4", "30 × 30 × 4");
    AddSquare(list, "35x35x2", "35 × 35 × 2");
    AddSquare(list, "35x35x3", "35 × 35 × 3");
    AddSquare(list, "40x40x1.5", "40 × 40 × 1,5");
    AddSquare(list, "40x40x2", "40 × 40 × 2");
    AddSquare(list, "40x40x2.5", "40 × 40 × 2,5");
    AddSquare(list, "40x40x3", "40 × 40 × 3");
    AddSquare(list, "40x40x4", "40 × 40 × 4");
    AddSquare(list, "45x45x2", "45 × 45 × 2");
    AddSquare(list, "45x45x3", "45 × 45 × 3");
    AddSquare(list, "50x50x2", "50 × 50 × 2");
    AddSquare(list, "50x50x2.5", "50 × 50 × 2,5");
    AddSquare(list, "50x50x3", "50 × 50 × 3");
    AddSquare(list, "50x50x4", "50 × 50 × 4");
    AddSquare(list, "50x50x5", "50 × 50 × 5");
    AddSquare(list, "60x60x2", "60 × 60 × 2");
    AddSquare(list, "60x60x2.5", "60 × 60 × 2,5");
    AddSquare(list, "60x60x3", "60 × 60 × 3");
    AddSquare(list, "60x60x4", "60 × 60 × 4");
    AddSquare(list, "60x60x5", "60 × 60 × 5");
    AddSquare(list, "70x70x3", "70 × 70 × 3");
    AddSquare(list, "70x70x4", "70 × 70 × 4");
    AddSquare(list, "70x70x5", "70 × 70 × 5");
    AddSquare(list, "80x80x3", "80 × 80 × 3");
    AddSquare(list, "80x80x4", "80 × 80 × 4");
    AddSquare(list, "80x80x5", "80 × 80 × 5");
    AddSquare(list, "80x80x6", "80 × 80 × 6");
    AddSquare(list, "90x90x3", "90 × 90 × 3");
    AddSquare(list, "90x90x4", "90 × 90 × 4");
    AddSquare(list, "90x90x5", "90 × 90 × 5");
    AddSquare(list, "100x100x3", "100 × 100 × 3");
    AddSquare(list, "100x100x4", "100 × 100 × 4");
    AddSquare(list, "100x100x5", "100 × 100 × 5");
    AddSquare(list, "100x100x6", "100 × 100 × 6");
    AddSquare(list, "100x100x8", "100 × 100 × 8");
    AddSquare(list, "120x120x4", "120 × 120 × 4");
    AddSquare(list, "120x120x5", "120 × 120 × 5");
    AddSquare(list, "120x120x6", "120 × 120 × 6");
    AddSquare(list, "120x120x8", "120 × 120 × 8");
    AddSquare(list, "140x140x5", "140 × 140 × 5");
    AddSquare(list, "140x140x6", "140 × 140 × 6");
    AddSquare(list, "140x140x8", "140 × 140 × 8");
    AddSquare(list, "150x150x5", "150 × 150 × 5");
    AddSquare(list, "150x150x6", "150 × 150 × 6");
    AddSquare(list, "150x150x8", "150 × 150 × 8");
    AddSquare(list, "160x160x5", "160 × 160 × 5");
    AddSquare(list, "160x160x6", "160 × 160 × 6");
    AddSquare(list, "160x160x8", "160 × 160 × 8");
    AddSquare(list, "180x180x6", "180 × 180 × 6");
    AddSquare(list, "180x180x8", "180 × 180 × 8");
    AddSquare(list, "200x200x6", "200 × 200 × 6");
    AddSquare(list, "200x200x8", "200 × 200 × 8");
    AddSquare(list, "200x200x10", "200 × 200 × 10");

    // Rechteckrohr
    AddRect(list, "20x10x1.5", "20 × 10 × 1,5");
    AddRect(list, "20x10x2", "20 × 10 × 2");
    AddRect(list, "25x15x1.5", "25 × 15 × 1,5");
    AddRect(list, "25x15x2", "25 × 15 × 2");
    AddRect(list, "30x10x1.5", "30 × 10 × 1,5");
    AddRect(list, "30x15x1.5", "30 × 15 × 1,5");
    AddRect(list, "30x15x2", "30 × 15 × 2");
    AddRect(list, "30x20x1.5", "30 × 20 × 1,5");
    AddRect(list, "30x20x2", "30 × 20 × 2");
    AddRect(list, "30x20x2.5", "30 × 20 × 2,5");
    AddRect(list, "30x20x3", "30 × 20 × 3");
    AddRect(list, "40x10x1.5", "40 × 10 × 1,5");
    AddRect(list, "40x20x1.5", "40 × 20 × 1,5");
    AddRect(list, "40x20x2", "40 × 20 × 2");
    AddRect(list, "40x20x2.5", "40 × 20 × 2,5");
    AddRect(list, "40x20x3", "40 × 20 × 3");
    AddRect(list, "40x25x2", "40 × 25 × 2");
    AddRect(list, "40x25x2.5", "40 × 25 × 2,5");
    AddRect(list, "40x25x3", "40 × 25 × 3");
    AddRect(list, "40x30x2", "40 × 30 × 2");
    AddRect(list, "40x30x2.5", "40 × 30 × 2,5");
    AddRect(list, "40x30x3", "40 × 30 × 3");
    AddRect(list, "50x20x2", "50 × 20 × 2");
    AddRect(list, "50x20x2.5", "50 × 20 × 2,5");
    AddRect(list, "50x20x3", "50 × 20 × 3");
    AddRect(list, "50x25x2", "50 × 25 × 2");
    AddRect(list, "50x25x2.5", "50 × 25 × 2,5");
    AddRect(list, "50x25x3", "50 × 25 × 3");
    AddRect(list, "50x30x2", "50 × 30 × 2");
    AddRect(list, "50x30x2.5", "50 × 30 × 2,5");
    AddRect(list, "50x30x3", "50 × 30 × 3");
    AddRect(list, "50x30x4", "50 × 30 × 4");
    AddRect(list, "50x40x2", "50 × 40 × 2");
    AddRect(list, "50x40x2.5", "50 × 40 × 2,5");
    AddRect(list, "50x40x3", "50 × 40 × 3");
    AddRect(list, "50x40x4", "50 × 40 × 4");
    AddRect(list, "60x20x2", "60 × 20 × 2");
    AddRect(list, "60x20x3", "60 × 20 × 3");
    AddRect(list, "60x30x2", "60 × 30 × 2");
    AddRect(list, "60x30x2.5", "60 × 30 × 2,5");
    AddRect(list, "60x30x3", "60 × 30 × 3");
    AddRect(list, "60x30x4", "60 × 30 × 4");
    AddRect(list, "60x40x2", "60 × 40 × 2");
    AddRect(list, "60x40x2.5", "60 × 40 × 2,5");
    AddRect(list, "60x40x3", "60 × 40 × 3");
    AddRect(list, "60x40x4", "60 × 40 × 4");
    AddRect(list, "60x40x5", "60 × 40 × 5");
    AddRect(list, "60x50x3", "60 × 50 × 3");
    AddRect(list, "60x50x4", "60 × 50 × 4");
    AddRect(list, "70x30x3", "70 × 30 × 3");
    AddRect(list, "70x40x3", "70 × 40 × 3");
    AddRect(list, "70x40x4", "70 × 40 × 4");
    AddRect(list, "70x50x3", "70 × 50 × 3");
    AddRect(list, "70x50x4", "70 × 50 × 4");
    AddRect(list, "80x30x3", "80 × 30 × 3");
    AddRect(list, "80x40x2", "80 × 40 × 2");
    AddRect(list, "80x40x3", "80 × 40 × 3");
    AddRect(list, "80x40x4", "80 × 40 × 4");
    AddRect(list, "80x40x5", "80 × 40 × 5");
    AddRect(list, "80x50x3", "80 × 50 × 3");
    AddRect(list, "80x50x4", "80 × 50 × 4");
    AddRect(list, "80x50x5", "80 × 50 × 5");
    AddRect(list, "80x60x3", "80 × 60 × 3");
    AddRect(list, "80x60x4", "80 × 60 × 4");
    AddRect(list, "80x60x5", "80 × 60 × 5");
    AddRect(list, "90x50x3", "90 × 50 × 3");
    AddRect(list, "90x50x4", "90 × 50 × 4");
    AddRect(list, "90x60x4", "90 × 60 × 4");
    AddRect(list, "100x40x3", "100 × 40 × 3");
    AddRect(list, "100x40x4", "100 × 40 × 4");
    AddRect(list, "100x50x3", "100 × 50 × 3");
    AddRect(list, "100x50x4", "100 × 50 × 4");
    AddRect(list, "100x50x5", "100 × 50 × 5");
    AddRect(list, "100x60x3", "100 × 60 × 3");
    AddRect(list, "100x60x4", "100 × 60 × 4");
    AddRect(list, "100x60x5", "100 × 60 × 5");
    AddRect(list, "100x80x4", "100 × 80 × 4");
    AddRect(list, "100x80x5", "100 × 80 × 5");
    AddRect(list, "100x80x6", "100 × 80 × 6");
    AddRect(list, "120x40x4", "120 × 40 × 4");
    AddRect(list, "120x50x4", "120 × 50 × 4");
    AddRect(list, "120x50x5", "120 × 50 × 5");
    AddRect(list, "120x60x4", "120 × 60 × 4");
    AddRect(list, "120x60x5", "120 × 60 × 5");
    AddRect(list, "120x60x6", "120 × 60 × 6");
    AddRect(list, "120x80x4", "120 × 80 × 4");
    AddRect(list, "120x80x5", "120 × 80 × 5");
    AddRect(list, "120x80x6", "120 × 80 × 6");
    AddRect(list, "120x100x5", "120 × 100 × 5");
    AddRect(list, "120x100x6", "120 × 100 × 6");
    AddRect(list, "140x60x5", "140 × 60 × 5");
    AddRect(list, "140x80x5", "140 × 80 × 5");
    AddRect(list, "140x80x6", "140 × 80 × 6");
    AddRect(list, "140x100x5", "140 × 100 × 5");
    AddRect(list, "140x100x6", "140 × 100 × 6");
    AddRect(list, "150x50x4", "150 × 50 × 4");
    AddRect(list, "150x50x5", "150 × 50 × 5");
    AddRect(list, "150x80x5", "150 × 80 × 5");
    AddRect(list, "150x80x6", "150 × 80 × 6");
    AddRect(list, "150x100x5", "150 × 100 × 5");
    AddRect(list, "150x100x6", "150 × 100 × 6");
    AddRect(list, "150x100x8", "150 × 100 × 8");
    AddRect(list, "160x80x5", "160 × 80 × 5");
    AddRect(list, "160x80x6", "160 × 80 × 6");
    AddRect(list, "160x100x5", "160 × 100 × 5");
    AddRect(list, "160x100x6", "160 × 100 × 6");
    AddRect(list, "160x120x6", "160 × 120 × 6");
    AddRect(list, "180x100x6", "180 × 100 × 6");
    AddRect(list, "180x100x8", "180 × 100 × 8");
    AddRect(list, "180x120x6", "180 × 120 × 6");
    AddRect(list, "200x100x5", "200 × 100 × 5");
    AddRect(list, "200x100x6", "200 × 100 × 6");
    AddRect(list, "200x100x8", "200 × 100 × 8");
    AddRect(list, "200x120x6", "200 × 120 × 6");
    AddRect(list, "200x120x8", "200 × 120 × 8");
    AddRect(list, "200x150x6", "200 × 150 × 6");
    AddRect(list, "200x150x8", "200 × 150 × 8");

    // C-Profil
    AddC(list, "30x15x2", "30 × 15 × 2");
    AddC(list, "30x15x2.5", "30 × 15 × 2,5");
    AddC(list, "40x20x2", "40 × 20 × 2");
    AddC(list, "40x20x2.5", "40 × 20 × 2,5");
    AddC(list, "40x20x3", "40 × 20 × 3");
    AddC(list, "40x25x2", "40 × 25 × 2");
    AddC(list, "40x25x3", "40 × 25 × 3");
    AddC(list, "50x25x2", "50 × 25 × 2");
    AddC(list, "50x25x2.5", "50 × 25 × 2,5");
    AddC(list, "50x25x3", "50 × 25 × 3");
    AddC(list, "50x30x3", "50 × 30 × 3");
    AddC(list, "60x30x2", "60 × 30 × 2");
    AddC(list, "60x30x2.5", "60 × 30 × 2,5");
    AddC(list, "60x30x3", "60 × 30 × 3");
    AddC(list, "60x30x4", "60 × 30 × 4");
    AddC(list, "60x40x3", "60 × 40 × 3");
    AddC(list, "60x40x4", "60 × 40 × 4");
    AddC(list, "80x40x3", "80 × 40 × 3");
    AddC(list, "80x40x4", "80 × 40 × 4");
    AddC(list, "80x40x5", "80 × 40 × 5");
    AddC(list, "80x50x3", "80 × 50 × 3");
    AddC(list, "80x50x4", "80 × 50 × 4");
    AddC(list, "100x40x3", "100 × 40 × 3");
    AddC(list, "100x40x4", "100 × 40 × 4");
    AddC(list, "100x50x3", "100 × 50 × 3");
    AddC(list, "100x50x4", "100 × 50 × 4");
    AddC(list, "100x50x5", "100 × 50 × 5");
    AddC(list, "100x60x4", "100 × 60 × 4");
    AddC(list, "120x50x3", "120 × 50 × 3");
    AddC(list, "120x50x4", "120 × 50 × 4");
    AddC(list, "120x50x5", "120 × 50 × 5");
    AddC(list, "120x60x4", "120 × 60 × 4");
    AddC(list, "120x60x5", "120 × 60 × 5");
    AddC(list, "140x60x4", "140 × 60 × 4");
    AddC(list, "140x60x5", "140 × 60 × 5");
    AddC(list, "160x60x5", "160 × 60 × 5");
    AddC(list, "160x80x5", "160 × 80 × 5");
    AddC(list, "160x80x6", "160 × 80 × 6");
    AddC(list, "180x70x5", "180 × 70 × 5");
    AddC(list, "200x80x6", "200 × 80 × 6");

    // U-Profil (kaltgeformt + gängige DIN-ähnliche Maße)
    AddU(list, "30x15x2", "30 × 15 × 2");
    AddU(list, "30x15x2.5", "30 × 15 × 2,5");
    AddU(list, "40x20x2", "40 × 20 × 2");
    AddU(list, "40x20x2.5", "40 × 20 × 2,5");
    AddU(list, "40x20x3", "40 × 20 × 3");
    AddU(list, "50x25x2", "50 × 25 × 2");
    AddU(list, "50x25x2.5", "50 × 25 × 2,5");
    AddU(list, "50x25x3", "50 × 25 × 3");
    AddU(list, "50x30x3", "50 × 30 × 3");
    AddU(list, "60x30x2.5", "60 × 30 × 2,5");
    AddU(list, "60x30x3", "60 × 30 × 3");
    AddU(list, "60x30x4", "60 × 30 × 4");
    AddU(list, "65x42x2.5", "65 × 42 × 2,5");
    AddU(list, "65x42x3", "65 × 42 × 3");
    AddU(list, "80x40x3", "80 × 40 × 3");
    AddU(list, "80x40x4", "80 × 40 × 4");
    AddU(list, "80x45x5", "80 × 45 × 5");
    AddU(list, "80x45x6", "80 × 45 × 6");
    AddU(list, "100x50x3", "100 × 50 × 3");
    AddU(list, "100x50x4", "100 × 50 × 4");
    AddU(list, "100x50x5", "100 × 50 × 5");
    AddU(list, "100x55x4", "100 × 55 × 4");
    AddU(list, "100x55x5", "100 × 55 × 5");
    AddU(list, "120x55x5", "120 × 55 × 5");
    AddU(list, "120x55x6", "120 × 55 × 6");
    AddU(list, "120x60x5", "120 × 60 × 5");
    AddU(list, "140x60x5", "140 × 60 × 5");
    AddU(list, "140x60x6", "140 × 60 × 6");
    AddU(list, "140x60x7", "140 × 60 × 7");
    AddU(list, "160x65x6", "160 × 65 × 6");
    AddU(list, "160x65x7.5", "160 × 65 × 7,5");
    AddU(list, "180x70x7", "180 × 70 × 7");
    AddU(list, "180x70x8", "180 × 70 × 8");
    AddU(list, "200x75x8.5", "200 × 75 × 8,5");
    AddU(list, "200x75x9", "200 × 75 × 9");
    AddU(list, "220x80x9", "220 × 80 × 9");
    AddU(list, "240x85x9.5", "240 × 85 × 9,5");
    AddU(list, "260x90x10", "260 × 90 × 10");
    AddU(list, "300x100x10", "300 × 100 × 10");

    // T-Profil
    AddT(list, "20x20x3", "20 × 20 × 3");
    AddT(list, "25x25x3", "25 × 25 × 3");
    AddT(list, "25x25x4", "25 × 25 × 4");
    AddT(list, "30x30x3", "30 × 30 × 3");
    AddT(list, "30x30x4", "30 × 30 × 4");
    AddT(list, "35x35x4", "35 × 35 × 4");
    AddT(list, "40x40x4", "40 × 40 × 4");
    AddT(list, "40x40x5", "40 × 40 × 5");
    AddT(list, "45x45x5", "45 × 45 × 5");
    AddT(list, "50x50x5", "50 × 50 × 5");
    AddT(list, "50x50x6", "50 × 50 × 6");
    AddT(list, "60x60x6", "60 × 60 × 6");
    AddT(list, "60x60x7", "60 × 60 × 7");
    AddT(list, "70x70x7", "70 × 70 × 7");
    AddT(list, "70x70x8", "70 × 70 × 8");
    AddT(list, "80x80x8", "80 × 80 × 8");
    AddT(list, "80x80x9", "80 × 80 × 9");
    AddT(list, "90x90x9", "90 × 90 × 9");
    AddT(list, "90x90x10", "90 × 90 × 10");
    AddT(list, "100x100x10", "100 × 100 × 10");
    AddT(list, "100x100x11", "100 × 100 × 11");
    AddT(list, "120x120x11", "120 × 120 × 11");
    AddT(list, "120x120x13", "120 × 120 × 13");
    AddT(list, "140x140x13", "140 × 140 × 13");
    AddT(list, "140x140x15", "140 × 140 × 15");
    AddT(list, "160x160x15", "160 × 160 × 15");
    AddT(list, "160x160x17", "160 × 160 × 17");
    AddT(list, "180x180x17", "180 × 180 × 17");
    AddT(list, "200x200x18", "200 × 200 × 18");
    AddT(list, "200x200x20", "200 × 200 × 20");

    // Vollstange / Rundstahl
    AddBar(list, "5", "Ø 5");
    AddBar(list, "6", "Ø 6");
    AddBar(list, "8", "Ø 8");
    AddBar(list, "10", "Ø 10");
    AddBar(list, "12", "Ø 12");
    AddBar(list, "14", "Ø 14");
    AddBar(list, "15", "Ø 15");
    AddBar(list, "16", "Ø 16");
    AddBar(list, "18", "Ø 18");
    AddBar(list, "20", "Ø 20");
    AddBar(list, "22", "Ø 22");
    AddBar(list, "24", "Ø 24");
    AddBar(list, "25", "Ø 25");
    AddBar(list, "28", "Ø 28");
    AddBar(list, "30", "Ø 30");
    AddBar(list, "32", "Ø 32");
    AddBar(list, "35", "Ø 35");
    AddBar(list, "36", "Ø 36");
    AddBar(list, "40", "Ø 40");
    AddBar(list, "45", "Ø 45");
    AddBar(list, "50", "Ø 50");
    AddBar(list, "55", "Ø 55");
    AddBar(list, "60", "Ø 60");
    AddBar(list, "65", "Ø 65");
    AddBar(list, "70", "Ø 70");
    AddBar(list, "75", "Ø 75");
    AddBar(list, "80", "Ø 80");
    AddBar(list, "90", "Ø 90");
    AddBar(list, "100", "Ø 100");

    return list;
  }

  private static void AddRound(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.Round, $"R-{key}", dimensions));

  private static void AddSquare(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.Square, $"Q-{key}", dimensions));

  private static void AddRect(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.Rectangular, $"P-{key}", dimensions));

  private static void AddC(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.CProfile, $"C-{key}", dimensions));

  private static void AddU(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.UProfile, $"U-{key}", dimensions));

  private static void AddT(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.TProfile, $"T-{key}", dimensions));

  private static void AddBar(List<PipeProfileDefinition> list, string key, string dimensions) =>
    list.Add(Create(PipeProfileKind.RoundBar, $"B-{key}", dimensions));

  private static PipeProfileDefinition Create(PipeProfileKind kind, string id, string dimensions) =>
    new()
    {
      Id = id,
      Kind = kind,
      Dimensions = dimensions,
      DisplayName = dimensions
    };
}