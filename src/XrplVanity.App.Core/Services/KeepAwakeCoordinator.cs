using XrplVanity.App.Core.Components;
using XrplVanity.App.Core.ViewModels;

namespace XrplVanity.App.Core.Services;

/// <summary>
/// Holds the computer awake from the moment a search starts until it is back to idle, when the
/// "keep the computer awake" setting is on. Follows the view model's state and that setting, and
/// lets go when disposed.
/// </summary>
public sealed class KeepAwakeCoordinator : IDisposable
{
    private readonly SearchViewModel _viewModel;
    private readonly IKeepAwakeService _service;
    private readonly object _gate = new();
    private bool _active;
    private bool _started;
    private bool _disposed;

    public KeepAwakeCoordinator(SearchViewModel viewModel, IKeepAwakeService service)
    {
        _viewModel = viewModel;
        _service = service;
    }

    /// <summary>Whether the coordinator is holding the computer awake now.</summary>
    public bool IsActive
    {
        get
        {
            lock (_gate)
            {
                return _active;
            }
        }
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed)
            {
                return;
            }

            _started = true;
        }

        _viewModel.Changed += Update;
        Update();
    }

    public void Dispose()
    {
        _viewModel.Changed -= Update;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_active)
            {
                _active = false;
                _service.SetActive(false);
            }
        }
    }

    /// <summary>
    /// Runs on whatever thread the view model raises Changed from, on every progress tick, so it only
    /// calls the service when the wanted state differs from the current one.
    /// </summary>
    private void Update()
    {
        bool wanted = _service.IsAvailable
            && _viewModel.State != SearchState.Idle
            && _viewModel.Settings.KeepAwakeWhileSearching;
        lock (_gate)
        {
            if (_disposed || wanted == _active)
            {
                return;
            }

            _active = wanted;
            _service.SetActive(wanted);
        }
    }
}
