using System;
using System.Collections.Generic;
using System.Linq;
using Mapsui;
using Mapsui.Fetcher;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Providers;
using Mapsui.Styles;
using NetTopologySuite.Geometries;
using SmasKunovice.Avalonia.Extensions;

namespace SmasKunovice.Avalonia.Models.Mapsui;

public class UpdatingSpeedVectorLayer : UpdatingLayer
{
    public int SpeedVectorMinutes
    {
        get => _speedVectorMinutes;
        set
        {
            _speedVectorMinutes = Math.Max(0, value);
            OnDataChanged(new DataChangedEventArgs(Name));
        }
    }

    private int _speedVectorMinutes;
    private readonly Dictionary<string, (GeometryFeature vector, PointFeature coord)> _features = new();
    private readonly VectorStyle _solidVectorStyle = new() 
    { 
        Line = new Pen
        {
            Color = Color.FromString("#c3fc05"),
            Width = 2
        }
    };

    public UpdatingSpeedVectorLayer(IProvider provider, IErrorDialogService errorDialogService, UpdatingPositionLayer? positionLayer = null, int speedVectorMinutes = 5) : base(provider, errorDialogService)
    {
        _speedVectorMinutes = speedVectorMinutes;
        if (positionLayer is not null)
            positionLayer.FeatureRemoved += async (sender, s) => await RemoveFeature(s);
    }

    protected override void ProcessUpdateFeatures(IEnumerable<PointFeature> updateFeatures)
    {
        foreach (var pointFeature in updateFeatures)
        {
            UpdateFeature(pointFeature);
        }
    }

    protected override void ReprocessFeatures(out HashSet<string> featuresToRemove)
    {
        featuresToRemove = [];
        foreach (var featureKv in _features)
        {
            UpdateFeature(featureKv.Value.coord, featuresToRemove);
        }
    }

    protected override IEnumerable<IFeature> GetInterfaceFeatures()
    {
        return _features.Values.Select(x => x.vector);
    }

    protected override bool RemoveFeatureInternal(string featureId)
    {
        var result = _features.Remove(featureId, out _);
        return result;
    }

    protected override void ClearCacheInternal()
    {
        _features.Clear();
    }
    
    private void UpdateFeature(PointFeature pointFeature, HashSet<string>? featuresToRemove = null)
    {
        var coordAx = pointFeature.Point.X;
        var coordAy = pointFeature.Point.Y;
        var featureId = pointFeature.GetScoutDataId();
        var scoutData = pointFeature.GetScoutData();
        var heading = scoutData.Odid.Location?.Direction;
        var speed = scoutData.Odid.Location?.SpeedHorizontal;
        if (heading is null || speed is null)
        {
            LogExtensions.LogWarning($"Horizontal speed [{speed.ToString() ?? "NULL"}] and heading [{heading.ToString() ?? "NULL"}] not found in feature [{featureId}]. Cannot create speed vector.", this);
            featuresToRemove?.Add(featureId);
            return;
        }

        _features[featureId] = (CreateSpeedVectorFeature(coordAx, coordAy, heading.Value, speed.Value), pointFeature);
    }
    
    private GeometryFeature CreateSpeedVectorFeature(double coordAx, double coordAy, int headingDegrees, float speedMps)
    {
        var (coordBx, coordBy) = CalculateVectorCoords(coordAx, coordAy, headingDegrees, speedMps);
        var geometryFactory = new GeometryFactory();
        
        // Create a MultiLineString with segments representing each minute interval
        var lineStrings = CreateDashedLineSegments(coordAx, coordAy, coordBx, coordBy, geometryFactory);
        var multiLineString = geometryFactory.CreateMultiLineString(lineStrings);
        
        var feature = new GeometryFeature(multiLineString);
        feature.Styles.Add(_solidVectorStyle);
        return feature;
    }

    private LineString[] CreateDashedLineSegments(double startX, double startY, double endX, double endY, GeometryFactory geometryFactory)
    {
        var totalDistance = Math.Sqrt(Math.Pow(endX - startX, 2) + Math.Pow(endY - startY, 2));
        
        // Calculate segment and gap lengths
        // Each interval gets a segment and a gap, except the last one which is just a segment
        var segmentLength = totalDistance / _speedVectorMinutes;
        var gapRatio = 0.15; // 15% gap, 85% segment
        var actualSegmentLength = segmentLength * (1 - gapRatio);
        
        // Direction vector
        var dirX = (endX - startX) / totalDistance;
        var dirY = (endY - startY) / totalDistance;
        
        var lineStrings = new List<LineString>();
        var currentDistance = 0.0;
        
        for (int i = 0; i < _speedVectorMinutes; i++)
        {
            // Start of this segment
            var segmentStartX = startX + dirX * currentDistance;
            var segmentStartY = startY + dirY * currentDistance;
            
            // End of this segment
            var segmentEndX = startX + dirX * (currentDistance + actualSegmentLength);
            var segmentEndY = startY + dirY * (currentDistance + actualSegmentLength);
            
            var cordA = new Coordinate(segmentStartX, segmentStartY);
            var cordB = new Coordinate(segmentEndX, segmentEndY);
            var lineString = geometryFactory.CreateLineString([cordA, cordB]);
            lineStrings.Add(lineString);
            
            // Move to next segment (segment + gap)
            currentDistance += segmentLength;
        }
        
        return lineStrings.ToArray();
    }

    private (double coordBx, double coordBy) CalculateVectorCoords(double coordAx, double coordAy, int headingDegrees, float speedMps)
    {
        var headingRadians = headingDegrees * Math.PI / 180.0;
        // Meters
        var distance = speedMps * _speedVectorMinutes * 60d;
        // EPSG:5514 is in meters, so safe to transform using pythagorean theorem
        // 0 deg. heading should be North, therefore sin and cos are swapped.
        var deltaX = distance * Math.Sin(headingRadians);
        var deltaY = distance * Math.Cos(headingRadians);
        var coordBx = coordAx + deltaX;
        var coordBy = coordAy + deltaY;

        return (coordBx, coordBy);
    }
}