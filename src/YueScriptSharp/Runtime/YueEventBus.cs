using System.Text.RegularExpressions;

namespace YueScriptSharp.Runtime;

/// <summary>
/// Thread-safe event dispatcher supporting descending <see cref="Attributes.YueHookAttribute.Priority"/> ordering
/// and exact or glob (<c>*</c>) <see cref="Attributes.YueHookAttribute.Filter"/> matching.
/// </summary>
public sealed class YueEventBus : IYueHookRegistry
{
    private sealed class Subscription
    {
        public required long Id { get; init; }
        public required string EventName { get; init; }
        public required Delegate Handler { get; init; }
        public required int Priority { get; init; }
        public required string? Filter { get; init; }
        public Regex? FilterRegex { get; init; }
    }

    private sealed class Unsubscriber(YueEventBus bus, string eventName, long id) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                bus.Unregister(eventName, id);
            }
        }
    }

#if NET9_0_OR_GREATER
    private readonly Lock _gate = new();
#else
    private readonly object _gate = new();
#endif
    private readonly Dictionary<string, List<Subscription>> _subscriptions = new(StringComparer.Ordinal);
    private long _nextId;

    /// <inheritdoc />
    public IDisposable RegisterHook(string eventName, Delegate handler, int priority = 0, string? filter = null)
    {
        if (string.IsNullOrWhiteSpace(eventName))
        {
            throw new ArgumentException("Event name cannot be null or whitespace.", nameof(eventName));
        }

        ArgumentNullException.ThrowIfNull(handler);

        long id = Interlocked.Increment(ref _nextId);
        Regex? regex = null;
        if (!string.IsNullOrEmpty(filter) && filter.Contains('*', StringComparison.Ordinal))
        {
            string escaped = "^" + Regex.Escape(filter).Replace(@"\*", ".*", StringComparison.Ordinal) + "$";
            regex = new Regex(escaped, RegexOptions.Compiled | RegexOptions.CultureInvariant);
        }

        var sub = new Subscription
        {
            Id = id,
            EventName = eventName,
            Handler = handler,
            Priority = priority,
            Filter = string.IsNullOrEmpty(filter) ? null : filter,
            FilterRegex = regex
        };

        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(eventName, out List<Subscription>? list))
            {
                list = [];
                _subscriptions[eventName] = list;
            }

            list.Add(sub);
            list.Sort(static (a, b) =>
            {
                int cmp = b.Priority.CompareTo(a.Priority);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });
        }

        return new Unsubscriber(this, eventName, id);
    }

    /// <summary>
    /// Publishes an event to all matching handlers in descending priority order.
    /// Returns the number of invoked handlers.
    /// </summary>
    public int Publish(string eventName, string? filterTag = null, params object?[] args)
    {
        if (string.IsNullOrWhiteSpace(eventName))
        {
            throw new ArgumentException("Event name cannot be null or whitespace.", nameof(eventName));
        }

        Subscription[] snapshot;
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(eventName, out List<Subscription>? list) || list.Count == 0)
            {
                return 0;
            }

            snapshot = list.ToArray();
        }

        int invoked = 0;
        foreach (Subscription sub in snapshot)
        {
            if (!MatchesFilter(sub, filterTag))
            {
                continue;
            }

            InvokeHandler(sub.Handler, args);
            invoked++;
        }

        return invoked;
    }

    /// <summary>
    /// Publishes an event with a single strongly-typed payload.
    /// </summary>
    public int Publish<TPayload>(string eventName, TPayload payload, string? filterTag = null)
    {
        return Publish(eventName, filterTag, new object?[] { payload });
    }

    public int GetHandlerCount(string eventName)
    {
        lock (_gate)
        {
            return _subscriptions.TryGetValue(eventName, out List<Subscription>? list) ? list.Count : 0;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _subscriptions.Clear();
        }
    }

    private void Unregister(string eventName, long id)
    {
        lock (_gate)
        {
            if (!_subscriptions.TryGetValue(eventName, out List<Subscription>? list))
            {
                return;
            }

            list.RemoveAll(s => s.Id == id);
            if (list.Count == 0)
            {
                _subscriptions.Remove(eventName);
            }
        }
    }

    private static bool MatchesFilter(Subscription sub, string? filterTag)
    {
        if (sub.Filter is null)
        {
            return true;
        }

        if (filterTag is null)
        {
            return false;
        }

        return sub.FilterRegex is not null
            ? sub.FilterRegex.IsMatch(filterTag)
            : string.Equals(sub.Filter, filterTag, StringComparison.Ordinal);
    }

    private static void InvokeHandler(Delegate handler, object?[] args)
    {
        // Fast-path common Action signatures to minimize reflection overhead in AOT environments.
        if (args.Length == 0 && handler is Action action0)
        {
            action0();
            return;
        }

        if (args.Length == 1 && handler is Action<object?> actionObj)
        {
            actionObj(args[0]);
            return;
        }

        if (handler is Action<object?[]> actionArr)
        {
            actionArr(args);
            return;
        }

        handler.DynamicInvoke(args);
    }
}
