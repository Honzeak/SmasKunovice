using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Mapsui;
using Mapsui.Fetcher;
using Mapsui.Layers;
using Mapsui.Providers;
using Mapsui.Styles;
using SmasKunovice.Avalonia.Extensions;

namespace SmasKunovice.Avalonia.Models.Mapsui;

/// <summary>
/// A layer that updates feature locations immediately without animations.
/// Based on AnimatedPointLayer but removes all animation functionality.
/// </summary>
public abstract class UpdatingLayer : BaseLayer, IAsyncDataFetcher, ILayerDataSource<IProvider>, IModifyFeatureLayer
{
    protected const int InactiveThresholdSeconds = 20;
    public event EventHandler<string>? FeatureRemoved;
    private readonly IProvider _dataSource;
    protected readonly IErrorDialogService ErrorDialogService;
    private FetchInfo? _fetchInfo;
    private bool _disposed;
    private readonly SemaphoreSlim _updateSemaphore = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(5));
    public override MRect? Extent => _dataSource.GetExtent();

    protected abstract void ProcessFeatures(IEnumerable<PointFeature> updateFeatures);
    protected abstract void ReprocessFeatures();
    protected abstract IEnumerable<IFeature> GetInterfaceFeatures();
    protected abstract bool RemoveFeatureInternal(string featureId);
    protected abstract void ClearCacheInternal();

    protected UpdatingLayer(IProvider dataSource, IErrorDialogService errorDialogService)
    {
        ErrorDialogService = errorDialogService ?? throw new ArgumentNullException(nameof(errorDialogService));
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
        Task.Run(PeriodicUpdateAsync, _cts.Token);
        if (_dataSource is IDynamic dynamic)
            dynamic.DataChanged += OnDataSourceDataChanged;
    }

    private async Task PeriodicUpdateAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await _timer.WaitForNextTickAsync(_cts.Token);
                try
                {
                    await UpdateDataAsync(false);
                }
                catch (Exception exception)
                {
                    LogExtensions.LogError(exception, "Error updating layer");
                    Dispose();
                    await _cts.CancelAsync();
                    await ErrorDialogService.ShowErrorDialogAsync("Error updating layer", exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Graceful shutdown handling
        }
    }

    private async void OnDataSourceDataChanged(object? sender, EventArgs e)
    {
        try
        {
            await UpdateDataAsync(true);
        }
        catch (Exception exception)
        {
            LogExtensions.LogError(exception, "Error updating layer");
            Dispose();
            await ErrorDialogService.ShowErrorDialogAsync("Error updating layer", exception);
        }
    }

    /// <summary>
    /// Re-generates features on the layer. Used when feature re-processing is required.
    /// </summary>
    public async Task RefreshData()
    {
        await UpdateDataAsync(false);
    }

    public void RefreshData(FetchInfo fetchInfo)
    {
        _fetchInfo = fetchInfo;
    }

    public void AbortFetch()
    {
    }

    public void ClearCache()
    {
        ClearCacheInternal();
    }

    public IProvider? DataSource => _dataSource;

    protected async Task UpdateDataAsync(bool fetchUpdates)
    {
        if (_fetchInfo is null) return;

        try
        {
            await _updateSemaphore.WaitAsync(_cts.Token);
            try
            {
                if (fetchUpdates)
                {
                    var updateFeatures = (await _dataSource.GetFeaturesAsync(_fetchInfo)).ToList();
                    var utcNow = DateTime.UtcNow;
                    var activeFeatures = updateFeatures.Where(f =>
                    {
                        var featureTimestamp = f.GetScoutData().Odid.Location?.GetTimestamp();
                        if (utcNow - featureTimestamp < TimeSpan.FromSeconds(InactiveThresholdSeconds))
                            return true;
                        
                        LogExtensions.LogDebug($"Refusing to add new feature [{f.GetScoutDataId()}] with stale timestamp [{featureTimestamp}] to layer.");
                        return false;
                    });
                    
                    ProcessFeatures(activeFeatures.Cast<PointFeature>());
                }
                else
                    ReprocessFeatures();

                OnDataChanged(new DataChangedEventArgs(Name));
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
            }
            finally
            {
                _updateSemaphore.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Copies all fields from source feature to target feature.
    /// </summary>
    protected static void CopyFeatureFields(IFeature source, IFeature target)
    {
        foreach (var field in source.Fields)
            target[field] = source[field];
    }

    public override IEnumerable<IFeature> GetFeatures(MRect? extent, double resolution)
    {
        var featureCollection = GetInterfaceFeatures();
        if (extent is null)
        {
            return new List<IFeature>();
        }

        var biggerRect = extent.Grow(
            SymbolStyle.DefaultWidth * 2 * resolution,
            SymbolStyle.DefaultHeight * 2 * resolution);

        return featureCollection.Where(f =>
        {
            var result = f.Extent?.Intersects(biggerRect) == true;
            return result;
        });
    }

    protected bool RemoveFeature(string featureId)
    {
        var removed = RemoveFeatureInternal(featureId);
        if (!removed)
            return false;

        FeatureRemoved?.Invoke(this, featureId);
        OnDataChanged(new DataChangedEventArgs(Name));
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        if (disposing)
        {
            _cts.Cancel();
            if (_dataSource is IDynamic dynamic)
                dynamic.DataChanged -= OnDataSourceDataChanged;

            ClearCache();
            FeatureRemoved = null;
            _timer.Dispose();
            _cts.Dispose();
        }

        _disposed = true;
        base.Dispose(disposing);
    }
}