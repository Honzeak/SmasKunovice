using System;
using System.Collections.Generic;
using System.Linq;
using Mapsui;
using Mapsui.Fetcher;
using Mapsui.Layers;
using Mapsui.Providers;
using Mapsui.Styles;
using SmasKunovice.Avalonia.Extensions;

namespace SmasKunovice.Avalonia.Models.Mapsui;

public class UpdatingTrajectoryLayer : UpdatingLayer
{
    private readonly Dictionary<string, LinkedList<PointFeature>> _features = new();
    private const int QueueCapacity = 500;

    public int ObservableQueueSize
    {
        get => _observableQueueSize;
        set
        {
            _observableQueueSize = Math.Clamp(value, 0, QueueCapacity);
            OnDataChanged(new DataChangedEventArgs(Name));
        }
    }

    private int _observableQueueSize = 1;

    public UpdatingTrajectoryLayer(IProvider dataSource, IErrorDialogService errorDialogService, UpdatingPositionLayer? positionLayer = null) : base(dataSource, errorDialogService)
    {
        Name = "TrajectoryLayer";
        Style = new SymbolStyle
        {
            Fill = new Brush(Color.FromString("#c3fc05")),
            Outline = new Pen(Color.Black, 2),
            SymbolScale = 0.15f,
            SymbolType = SymbolType.Ellipse
        };

        if (positionLayer is not null)
            positionLayer.FeatureRemoved += async (sender, s) => await RemoveFeature(s);
    }

    protected override void ProcessUpdateFeatures(IEnumerable<PointFeature> updateFeatures)
    {
        foreach (var updateFeature in updateFeatures)
        {
            var featureId = updateFeature.GetScoutDataId();

            if (!_features.TryGetValue(featureId, out var existingFeature))
            {
                var trajectoryLog = new LinkedList<PointFeature>();
                trajectoryLog.AddFirst(updateFeature);
                _features[featureId] = trajectoryLog;
            }
            else
            {
                // In return method, we skip the first point, so we need to track capacity + 1 points
                if (existingFeature.Count >= QueueCapacity + 1)
                    existingFeature.RemoveLast();
                existingFeature.AddFirst(updateFeature);
            }
        }
    }

    protected override void ReprocessFeatures(out HashSet<string> featuresToRemove)
    {
        // This layer doesn't need to reprocess
        featuresToRemove = [];
    }

    protected override IEnumerable<IFeature> GetInterfaceFeatures()
    {
        return _features.Values.SelectMany(log => log.Skip(1).Take(_observableQueueSize)).ToList();
    }

    protected override bool RemoveFeatureInternal(string featureId)
    {
        return _features.Remove(featureId, out _);
    }

    protected override void ClearCacheInternal()
    {
        _features.Clear();
    }
}