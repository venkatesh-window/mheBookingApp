using MHE.Application.Modules.Validation;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.Routing;
using MHE.Domain.Tracking;
using Factory = MHE.Domain.Entities.Factory;

namespace MHE.UnitTests;

public sealed class Phase9GpsAndRoutingValidationTests
{
    private readonly DateTimeOffset _now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void DatasetValidation_CleanVsCorruptedDataset_DetectsDefectsWithoutSilentCorrection()
    {
        var fac = new Factory
        {
            Code = "PLT_VAL",
            Name = "Pilot Validation",
            CenterLatitude = 28.5010,
            CenterLongitude = 77.2010,
            GeofenceRadiusMeters = 1500,
            IsPilot = true
        };
        var cfg = new FactoryDispatchConfig { FactoryId = fac.Id, InitialRadiusMeters = 100, RadiusIncrementMeters = 100, ExpansionIntervalSeconds = 13, MaxRadiusMeters = 1000 };
        var n1 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "N1", Name = "Gate", Latitude = 28.5005, Longitude = 77.2000 };
        var n2 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "N2", Name = "Bay", Latitude = 28.5015, Longitude = 77.2000 };
        var e12 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = n2.Id, EdgeCode = "E12", DistanceMeters = 111.2, SpeedLimitMps = 4.0, IsOneWay = false, RoadStatus = RoadStatus.Open };
        var pLoc = new FactoryLocation { FactoryId = fac.Id, Code = "P1", Name = "Pick", Latitude = 28.5005, Longitude = 77.2000, IsPickupAllowed = true, IsDropAllowed = false, IsActive = true };
        var dLoc = new FactoryLocation { FactoryId = fac.Id, Code = "D1", Name = "Drop", Latitude = 28.5015, Longitude = 77.2000, IsPickupAllowed = false, IsDropAllowed = true, IsActive = true };
        var mt = new MheType { FactoryId = fac.Id, Code = "FL_3T", Name = "Forklift 3T", MinCapacityKg = 500, MaxCapacityKg = 3000, IsActive = true };
        var asset = new MheAsset { FactoryId = fac.Id, MheTypeId = mt.Id, AssetNumber = "PLT-1", CapacityKg = 2500, OperationalStatus = MheOperationalStatus.Operational, AvailabilityStatus = MheAvailabilityStatus.Available };
        var drvId = Guid.NewGuid();
        var assign = new DriverFactoryAssignment { FactoryId = fac.Id, DriverId = drvId, IsActive = true };
        var qual = new DriverQualification { FactoryId = fac.Id, DriverId = drvId, MheTypeId = mt.Id, CertificationCode = "C1", ValidFrom = _now.AddDays(-5), IsActive = true };

        var cleanSnap = new FactoryValidationSnapshot(fac, cfg, [pLoc, dLoc], [n1, n2], [e12], [mt], [asset], [assign], [qual], []);
        var cleanReport = FactoryDatasetValidationService.EvaluateSnapshot(cleanSnap, _now);

        Assert.True(cleanReport.IsReadyForOperations);
        Assert.Equal(0, cleanReport.ErrorsCount);
        Assert.Equal(1, cleanReport.ConnectedComponentCount);

        // Corrupt dataset: out-of-geofence location, isolated node, mismatched edge distance, out-of-range asset capacity
        var badLoc = new FactoryLocation { FactoryId = fac.Id, Code = "BAD_LOC", Name = "Outside", Latitude = 28.6000, Longitude = 77.3000, IsPickupAllowed = true, IsDropAllowed = true, IsActive = true };
        var orphanNode = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "N_ORPH", Name = "Orphan", Latitude = 28.5020, Longitude = 77.2020 };
        var badEdge = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = n2.Id, EdgeCode = "E_MISMATCH", DistanceMeters = 900.0, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var badAsset = new MheAsset { FactoryId = fac.Id, MheTypeId = mt.Id, AssetNumber = "OVER-CAP", CapacityKg = 9000, OperationalStatus = MheOperationalStatus.Operational, AvailabilityStatus = MheAvailabilityStatus.Available };

        var corruptSnap = new FactoryValidationSnapshot(
            fac, cfg, [pLoc, dLoc, badLoc], [n1, n2, orphanNode], [e12, badEdge], [mt], [asset, badAsset], [assign], [qual], []);
        var corruptReport = FactoryDatasetValidationService.EvaluateSnapshot(corruptSnap, _now);

        Assert.False(corruptReport.IsReadyForOperations);
        Assert.Contains(corruptReport.Findings, f => f.Code == "LOCATION_OUTSIDE_GEOFENCE");
        Assert.Contains(corruptReport.Findings, f => f.Code == "LOCATION_OFF_ROAD_NETWORK");
        Assert.Contains(corruptReport.Findings, f => f.Code == "DISCONNECTED_ROAD_COMPONENTS");
        Assert.Contains(corruptReport.Findings, f => f.Code == "ISOLATED_ROAD_NODE");
        Assert.Contains(corruptReport.Findings, f => f.Code == "EDGE_DISTANCE_GEOMETRY_MISMATCH");
        Assert.Contains(corruptReport.Findings, f => f.Code == "ASSET_CAPACITY_OUT_OF_RANGE");
        Assert.Equal(9000m, badAsset.CapacityKg); // Must never silently alter data
    }

    [Fact]
    public void RealWorldGpsScenarios_IndoorDegradation_Drift_Loss_And_Stationary_StayBounded()
    {
        var filter = new KalmanGpsFilter2D();
        var kfParams = new KalmanFilterParameters(ProcessNoiseAccelMps2: 0.55, MinMeasurementStdMeters: 4.0, MaxMeasurementStdMeters: 80.0, ResetTimeoutSeconds: 60.0);
        const double originLat = 28.5005;
        const double originLon = 77.2000;

        // Scenario A: Normal + Indoor Degradation (accuracy degrades from 5m to 42m mid-corridor) + Slow Drift
        KalmanDriverState? state = null;
        double sumErrSqIndoor = 0;
        double sumRawSqIndoor = 0;
        const int steps = 25;

        for (var i = 0; i < steps; i++)
        {
            var trueY = i * 3.5;
            var indoorFactor = i >= 10 && i <= 18 ? 1 : 0;
            var accuracy = indoorFactor == 1 ? 42.0 : 5.0;
            var jitterX = indoorFactor == 1 ? ((i % 2 == 0 ? 1 : -1) * 18.0) : (2.2 * Math.Sin(i));
            var jitterY = indoorFactor == 1 ? (6.0 * Math.Cos(i)) : 1.0;

            var (rawLat, rawLon) = GeoMath.FromLocalMeters(jitterX, trueY + jitterY, originLat, originLon);
            var (trueLat, trueLon) = GeoMath.FromLocalMeters(0, trueY, originLat, originLon);
            var res = filter.Step(state, rawLat, rawLon, accuracy, 3.5, 0.0, _now.AddSeconds(i), kfParams);
            state = res.NextState;

            if (indoorFactor == 1)
            {
                var rErr = GeoMath.HaversineMeters(rawLat, rawLon, trueLat, trueLon);
                var fErr = GeoMath.HaversineMeters(res.FilteredLatitude, res.FilteredLongitude, trueLat, trueLon);
                sumRawSqIndoor += rErr * rErr;
                sumErrSqIndoor += fErr * fErr;
            }
        }

        var indoorRawRms = Math.Sqrt(sumRawSqIndoor / 9.0);
        var indoorFiltRms = Math.Sqrt(sumErrSqIndoor / 9.0);
        Assert.True(indoorFiltRms < indoorRawRms * 0.70, $"Indoor Kalman RMS ({indoorFiltRms:F2}m) must strongly beat degraded raw RMS ({indoorRawRms:F2}m).");

        // Scenario B: Temporary 90s GPS loss resets filter cleanly without extrapolating wildly
        var (reacquiredLat, reacquiredLon) = GeoMath.FromLocalMeters(10, 200, originLat, originLon);
        var resetStep = filter.Step(state, reacquiredLat, reacquiredLon, 6.0, 2.0, 0.0, _now.AddSeconds(steps + 90), kfParams);
        Assert.Equal(1, resetStep.NextState.SampleCount);
        Assert.True(GeoMath.HaversineMeters(resetStep.FilteredLatitude, resetStep.FilteredLongitude, reacquiredLat, reacquiredLon) < 2.0);

        // Scenario C: Stationary at pickup dock (jitter +/- 3.5m around fixed dock): speed & displacement stay near dock
        KalmanDriverState? statState = null;
        double maxStationaryDrift = 0;
        for (var i = 0; i < 15; i++)
        {
            var dx = (i % 2 == 0 ? 3.2 : -3.2);
            var (lat, lon) = GeoMath.FromLocalMeters(dx, Math.Sin(i) * 2.0, originLat, originLon);
            var step = filter.Step(statState, lat, lon, 6.0, 0.0, null, _now.AddSeconds(200 + i), kfParams);
            statState = step.NextState;
            var drift = GeoMath.HaversineMeters(step.FilteredLatitude, step.FilteredLongitude, originLat, originLon);
            if (drift > maxStationaryDrift) maxStationaryDrift = drift;
        }
        Assert.True(maxStationaryDrift < 5.0, $"Stationary filtered drift exceeded 5m ({maxStationaryDrift:F2}m).");
    }

    [Fact]
    public void PilotRoadGraph_AStarValidation_EnforcesOneWay_Restricted_Weight_And_Detours()
    {
        var fid = Guid.NewGuid();
        var engine = new AStarRoutingEngine();

        var gate = new RoadNodeModel(Guid.NewGuid(), fid, "PN_GATE", "Gate", RoadNodeType.Intersection, 28.5000, 77.2000, false, true);
        var dockA = new RoadNodeModel(Guid.NewGuid(), fid, "PN_DOCK_A", "Dock A", RoadNodeType.StationEntry, 28.5005, 77.2000, false, true);
        var j1 = new RoadNodeModel(Guid.NewGuid(), fid, "PN_J1", "J1", RoadNodeType.Junction, 28.5010, 77.2000, false, true);
        var j2 = new RoadNodeModel(Guid.NewGuid(), fid, "PN_J2", "J2", RoadNodeType.Junction, 28.5015, 77.2000, false, true);
        var bayB1 = new RoadNodeModel(Guid.NewGuid(), fid, "PN_BAY_B1", "Bay B1", RoadNodeType.StationEntry, 28.5015, 77.2015, false, true);
        var craneHazard = new RoadNodeModel(Guid.NewGuid(), fid, "PN_CRANE_HAZARD", "Hazard", RoadNodeType.Checkpoint, 28.5020, 77.2015, true, true);
        var loopE = new RoadNodeModel(Guid.NewGuid(), fid, "PN_LOOP_E", "Loop E", RoadNodeType.Junction, 28.5020, 77.2008, false, true);
        var stgC = new RoadNodeModel(Guid.NewGuid(), fid, "PN_STG_C", "Staging C", RoadNodeType.StationEntry, 28.5025, 77.2005, false, true);

        RoadEdgeModel MakeEdge(RoadNodeModel a, RoadNodeModel b, string code, bool oneWay = false, RoadStatus status = RoadStatus.Open, bool restricted = false, double? maxKg = 6000) =>
            new(Guid.NewGuid(), fid, a.Id, b.Id, code, Math.Round(GeoMath.HaversineMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude), 1),
                RoadType.MainAisle, oneWay, status, restricted, [], maxKg, 5.0, 3.5, 4.0);

        var eGateDock = MakeEdge(gate, dockA, "PE_GATE_DOCK");
        var eDockJ1 = MakeEdge(dockA, j1, "PE_DOCK_J1");
        var eJ1J2 = MakeEdge(j1, j2, "PE_J1_J2");
        var eJ2B1 = MakeEdge(j2, bayB1, "PE_J2_B1_ONEWAY", oneWay: true);
        var eB1J1 = MakeEdge(bayB1, j1, "PE_B1_J1_RETURN", oneWay: true);
        var eJ2Loop = MakeEdge(j2, loopE, "PE_J2_LOOP");
        var eLoopStgC = MakeEdge(loopE, stgC, "PE_LOOP_STGC");
        var eRestricted = MakeEdge(bayB1, craneHazard, "PE_RESTRICTED_CRANE", restricted: true, maxKg: 4000);
        var eClosed = MakeEdge(craneHazard, stgC, "PE_CLOSED_MAINT", status: RoadStatus.Closed);

        var graph = RoadGraphBuilder.Build(
            fid,
            [gate, dockA, j1, j2, bayB1, craneHazard, loopE, stgC],
            [eGateDock, eDockJ1, eJ1J2, eJ2B1, eB1J1, eJ2Loop, eLoopStgC, eRestricted, eClosed]);

        // Bay B1 -> Staging C must follow one-way return loop (PE_B1_J1_RETURN -> PE_J1_J2 -> PE_J2_LOOP -> PE_LOOP_STGC), never reverse one-way or restricted/closed crane path
        var route = engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, bayB1.Latitude, bayB1.Longitude, stgC.Latitude, stgC.Longitude, "PILOT_FL_3T", AssetWeightKg: 3000),
            RouteLegType.LegToDestination,
            _now);

        Assert.True(route.IsSuccess);
        Assert.Equal([eB1J1.Id, eJ1J2.Id, eJ2Loop.Id, eLoopStgC.Id], route.Value.EdgeIds);
        Assert.DoesNotContain(eJ2B1.Id, route.Value.EdgeIds);
        Assert.DoesNotContain(eRestricted.Id, route.Value.EdgeIds);
        Assert.DoesNotContain(eClosed.Id, route.Value.EdgeIds);

        // Overweight MHE (7500 kg > 6000 kg limit) must fail cleanly without fabricating a path
        var overweight = engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, dockA.Latitude, dockA.Longitude, stgC.Latitude, stgC.Longitude, "PILOT_FL_3T", AssetWeightKg: 7500),
            RouteLegType.LegToDestination,
            _now);

        Assert.False(overweight.IsSuccess);
        Assert.Equal("NO_VALID_ROUTE", overweight.Error.Code);
    }
}
