namespace RohreZuschnittOptimierung.Models;

public sealed class CutPartEntry
{
  public string? DrawingName { get; set; }
  public string? PdfPath { get; set; }
  public string? ProfileId { get; set; }
  public string? Material { get; set; }
  public string? ProfileLabel { get; set; }
  public double LengthMm { get; set; }
  public double MiterEnd1Deg { get; set; }
  public double MiterEnd2Deg { get; set; }
  public int Quantity { get; set; } = 1;

  public string MiterSummary => MiterNotation.Format(MiterEnd1Deg, MiterEnd2Deg);

  public bool HasBothMiters => MiterNotation.HasBothMiters(MiterEnd1Deg, MiterEnd2Deg);

  public bool HasSingleMiter => MiterNotation.HasSingleMiter(MiterEnd1Deg, MiterEnd2Deg);

  public string ProfileDisplay =>
    string.IsNullOrWhiteSpace(ProfileLabel)
      ? (string.IsNullOrWhiteSpace(ProfileId) ? "-" : ProfileId)
      : ProfileLabel!;
}

public static class MiterNotation
{
  public static string Format(double end1Deg, double end2Deg)
  {
    var e1 = IsSquare(end1Deg) ? "0°" : $"{end1Deg:0}°";
    var e2 = IsSquare(end2Deg) ? "0°" : $"{end2Deg:0}°";

    if (IsSquare(end1Deg) && IsSquare(end2Deg))
      return "lotrecht";

    if (HasSingleMiter(end1Deg, end2Deg))
      return $"{(IsSquare(end1Deg) ? end2Deg : end1Deg):0}° (eine Seite, drehbar)";

    return $"{e1} / {e2}";
  }

  public static bool HasSingleMiter(double end1Deg, double end2Deg) =>
    (IsMiter(end1Deg) && IsSquare(end2Deg)) || (IsMiter(end2Deg) && IsSquare(end1Deg));

  public static bool HasBothMiters(double end1Deg, double end2Deg) =>
    IsMiter(end1Deg) && IsMiter(end2Deg);

  /// <summary>
  /// Schnittwinkel zur Rohrlängsachse: 0°/90°/180° = lotrecht.
  /// 45° und 135° sind gleich steil, aber entgegengesetzt geneigt.
  /// </summary>
  public static double NormalizeInputAngle(double angleDeg)
  {
    if (angleDeg < 0)
      throw new InvalidOperationException("Gehrung darf nicht negativ sein.");

    if (angleDeg > 180.01)
      throw new InvalidOperationException("Gehrung muss zwischen 0° und 180° liegen (0°/90°/180° = lotrecht).");

    if (IsSquare(angleDeg))
      return 0;

    return angleDeg;
  }

  public static bool IsSquare(double angleDeg) =>
    angleDeg <= 0.1
    || Math.Abs(angleDeg - 90) < 0.15
    || Math.Abs(angleDeg - 180) < 0.15;

  public static bool IsMiter(double angleDeg) => !IsSquare(angleDeg);

  /// <summary>Abweichung von der Lotrechten: 45° → −45, 135° → +45.</summary>
  public static double LeanFromPerpendicular(double angleDeg)
  {
    if (IsSquare(angleDeg))
      return 0;

    return angleDeg - 90;
  }

  public static double LeanMagnitude(double angleDeg) =>
    Math.Abs(LeanFromPerpendicular(angleDeg));

  /// <summary>−1 = Neigung wie 45°, +1 = Neigung wie 135°, 0 = lotrecht.</summary>
  public static int LeanSign(double angleDeg)
  {
    var lean = LeanFromPerpendicular(angleDeg);
    if (Math.Abs(lean) < 0.1)
      return 0;
    return lean < 0 ? -1 : 1;
  }

  /// <summary>
  /// Einzug für die Rohrzeichnung. Rechtes Ende ist gespiegelt, damit 45° und 135°
  /// entgegengesetzt wirken (Trapez), nicht als parallele 45°-Schnitte.
  /// </summary>
  public static (double TopInset, double BottomInset) EndInsets(
    double tubeHeight,
    double angleDeg,
    bool rightEnd = false)
  {
    var mag = LeanMagnitude(angleDeg);
    if (mag <= 0.1)
      return (0, 0);

    var lean = LeanSign(angleDeg);
    if (lean == 0)
      return (0, 0);

    var inset = Math.Min(tubeHeight * 0.45, tubeHeight * Math.Tan(mag * Math.PI / 180.0) * 0.38);
    // Links: 45° → oben, 135° → unten. Rechts gespiegelt → 45/135 = Trapez.
    var topInset = rightEnd ? lean > 0 : lean < 0;
    return topInset ? (inset, 0) : (0, inset);
  }
}