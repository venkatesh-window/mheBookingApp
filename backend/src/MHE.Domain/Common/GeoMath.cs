namespace MHE.Domain.Common;

public static class GeoMath
{
    public const double EarthRadiusMeters = 6_371_000.0;

    public static bool IsValidCoordinate(double latitude, double longitude) =>
        !double.IsNaN(latitude)
        && !double.IsInfinity(latitude)
        && !double.IsNaN(longitude)
        && !double.IsInfinity(longitude)
        && latitude is >= -90.0 and <= 90.0
        && longitude is >= -180.0 and <= 180.0;

    public static double HaversineMeters(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = DegreesToRadians(lat2 - lat1);
        var dLon = DegreesToRadians(lon2 - lon1);
        var rLat1 = DegreesToRadians(lat1);
        var rLat2 = DegreesToRadians(lat2);

        var sinHalfLat = Math.Sin(dLat / 2.0);
        var sinHalfLon = Math.Sin(dLon / 2.0);

        var a = (sinHalfLat * sinHalfLat) +
                (Math.Cos(rLat1) * Math.Cos(rLat2) * sinHalfLon * sinHalfLon);
        var c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0.0, 1.0 - a)));
        return EarthRadiusMeters * c;
    }

    public static (double MinLat, double MaxLat, double MinLon, double MaxLon) ComputeBoundingBox(
        double centerLat,
        double centerLon,
        double radiusMeters)
    {
        var latDelta = (radiusMeters / EarthRadiusMeters) * (180.0 / Math.PI);
        var cosLat = Math.Max(0.01, Math.Abs(Math.Cos(DegreesToRadians(centerLat))));
        var lonDelta = latDelta / cosLat;

        return (
            Math.Max(-90.0, centerLat - latDelta),
            Math.Min(90.0, centerLat + latDelta),
            Math.Max(-180.0, centerLon - lonDelta),
            Math.Min(180.0, centerLon + lonDelta)
        );
    }

    private static double DegreesToRadians(double deg) => deg * (Math.PI / 180.0);
    private static double RadiansToDegrees(double rad) => rad * (180.0 / Math.PI);

    public sealed record SegmentProjection(
        double ProjectedLatitude,
        double ProjectedLongitude,
        double FractionT,
        double PerpendicularDistanceMeters,
        double SegmentLengthMeters);

    public sealed record PolylineProgress(
        int ClosestSegmentIndex,
        double SnappedLatitude,
        double SnappedLongitude,
        double DeviationDistanceMeters,
        double RemainingDistanceMeters,
        double TotalDistanceMeters);

    public static double ComputeBearingDegrees(double lat1, double lon1, double lat2, double lon2)
    {
        var rLat1 = DegreesToRadians(lat1);
        var rLat2 = DegreesToRadians(lat2);
        var dLon = DegreesToRadians(lon2 - lon1);

        var y = Math.Sin(dLon) * Math.Cos(rLat2);
        var x = (Math.Cos(rLat1) * Math.Sin(rLat2)) - (Math.Sin(rLat1) * Math.Cos(rLat2) * Math.Cos(dLon));
        var brng = RadiansToDegrees(Math.Atan2(y, x));
        return (brng + 360.0) % 360.0;
    }

    public static double AngularDifferenceDegrees(double angleA, double angleB)
    {
        var diff = Math.Abs(angleA - angleB) % 360.0;
        return diff > 180.0 ? 360.0 - diff : diff;
    }

    /// <summary>
    /// Orthogonally projects point P onto segment A->B using local tangent plane scaling.
    /// </summary>
    public static SegmentProjection ProjectPointToSegment(
        double pointLat,
        double pointLon,
        double aLat,
        double aLon,
        double bLat,
        double bLon)
    {
        var refLat = (aLat + bLat) * 0.5;
        var metersPerDegLat = EarthRadiusMeters * (Math.PI / 180.0);
        var metersPerDegLon = Math.Max(1.0, metersPerDegLat * Math.Cos(DegreesToRadians(refLat)));

        var ax = (aLon - aLon) * metersPerDegLon; // 0
        var ay = (aLat - aLat) * metersPerDegLat; // 0
        var bx = (bLon - aLon) * metersPerDegLon;
        var by = (bLat - aLat) * metersPerDegLat;
        var px = (pointLon - aLon) * metersPerDegLon;
        var py = (pointLat - aLat) * metersPerDegLat;

        var dx = bx - ax;
        var dy = by - ay;
        var lenSq = (dx * dx) + (dy * dy);
        var segLen = HaversineMeters(aLat, aLon, bLat, bLon);

        double t;
        if (lenSq <= 1e-9)
        {
            t = 0.0;
        }
        else
        {
            t = Math.Clamp(((px * dx) + (py * dy)) / lenSq, 0.0, 1.0);
        }

        var projLat = aLat + (t * (bLat - aLat));
        var projLon = aLon + (t * (bLon - aLon));
        var perp = HaversineMeters(pointLat, pointLon, projLat, projLon);
        return new SegmentProjection(projLat, projLon, t, perp, segLen);
    }

    public static PolylineProgress ComputePolylineProgress(
        IReadOnlyList<double[]> polyline,
        double pointLat,
        double pointLon)
    {
        if (polyline.Count == 0)
            return new PolylineProgress(-1, pointLat, pointLon, double.PositiveInfinity, 0, 0);

        if (polyline.Count == 1)
        {
            var dist = HaversineMeters(pointLat, pointLon, polyline[0][0], polyline[0][1]);
            return new PolylineProgress(0, polyline[0][0], polyline[0][1], dist, dist, 0);
        }

        var segLengths = new double[polyline.Count - 1];
        double total = 0;
        int bestIdx = 0;
        double bestDist = double.PositiveInfinity;
        SegmentProjection bestProj = new(polyline[0][0], polyline[0][1], 0, bestDist, 0);

        for (var i = 0; i < polyline.Count - 1; i++)
        {
            var a = polyline[i];
            var b = polyline[i + 1];
            var proj = ProjectPointToSegment(pointLat, pointLon, a[0], a[1], b[0], b[1]);
            segLengths[i] = proj.SegmentLengthMeters;
            total += proj.SegmentLengthMeters;

            if (proj.PerpendicularDistanceMeters < bestDist)
            {
                bestDist = proj.PerpendicularDistanceMeters;
                bestIdx = i;
                bestProj = proj;
            }
        }

        var remainingOnBest = segLengths[bestIdx] * (1.0 - bestProj.FractionT);
        var remainingAfter = 0.0;
        for (var j = bestIdx + 1; j < segLengths.Length; j++)
        {
            remainingAfter += segLengths[j];
        }

        return new PolylineProgress(
            bestIdx,
            bestProj.ProjectedLatitude,
            bestProj.ProjectedLongitude,
            bestDist,
            Math.Max(0.0, remainingOnBest + remainingAfter),
            total);
    }

    public static (double XMeters, double YMeters) ToLocalMeters(
        double latitude,
        double longitude,
        double originLatitude,
        double originLongitude)
    {
        var metersPerDegLat = EarthRadiusMeters * (Math.PI / 180.0);
        var metersPerDegLon = Math.Max(1.0, metersPerDegLat * Math.Cos(DegreesToRadians(originLatitude)));
        var x = (longitude - originLongitude) * metersPerDegLon;
        var y = (latitude - originLatitude) * metersPerDegLat;
        return (x, y);
    }

    public static (double Latitude, double Longitude) FromLocalMeters(
        double xMeters,
        double yMeters,
        double originLatitude,
        double originLongitude)
    {
        var metersPerDegLat = EarthRadiusMeters * (Math.PI / 180.0);
        var metersPerDegLon = Math.Max(1.0, metersPerDegLat * Math.Cos(DegreesToRadians(originLatitude)));
        var lat = originLatitude + (yMeters / metersPerDegLat);
        var lon = originLongitude + (xMeters / metersPerDegLon);
        return (Math.Clamp(lat, -90.0, 90.0), Math.Clamp(lon, -180.0, 180.0));
    }
}
