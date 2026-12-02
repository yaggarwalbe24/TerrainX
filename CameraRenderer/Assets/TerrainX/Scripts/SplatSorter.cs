using System;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Keeps point indices ordered from far to near, which transparent splats need.
/// Sorting runs on a worker thread, so new points can appear a moment late.
/// </summary>
public sealed class SplatSorter : IDisposable
{
    const float Interval = 0.1f; // seconds between sorts while points arrive

    readonly Vector3[] positions;
    readonly float[] keys;
    readonly int[] order;
    Task task;
    Vector3 direction;
    int sortingCount, generation, taskGeneration;
    float nextSort;

    public GraphicsBuffer Buffer { get; private set; }

    /// <summary>How many points the buffer currently orders.</summary>
    public int Count { get; private set; }

    public SplatSorter(int capacity)
    {
        positions = new Vector3[capacity];
        keys = new float[capacity];
        order = new int[capacity];
        Buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, capacity, 4);
    }

    /// <summary>Call when the points are replaced, so that an old order is not used.</summary>
    public void Reset()
    {
        generation++;
        Count = 0;
        sortingCount = 0;
        nextSort = 0f;
    }

    /// <summary>Publishes a finished sort and starts the next one if the view or the points changed.</summary>
    public void Update(int count, Func<int, Vector3> position, Vector3 forward)
    {
        if (task != null)
        {
            if (!task.IsCompleted) return;
            if (task.IsFaulted) Debug.LogException(task.Exception);
            else if (taskGeneration == generation)
            {
                Buffer.SetData(order, 0, 0, sortingCount);
                Count = sortingCount;
            }
            task = null;
        }

        bool turned = Vector3.Angle(forward, direction) > 1f;
        bool grown = count != sortingCount && Time.unscaledTime >= nextSort;
        if (count == 0 || !(turned || grown)) return;

        for (int i = 0; i < count; i++) positions[i] = position(i);
        direction = forward;
        sortingCount = count;
        taskGeneration = generation;
        nextSort = Time.unscaledTime + Interval;
        Vector3 f = forward;
        int n = count;
        task = Task.Run(() =>
        {
            for (int i = 0; i < n; i++)
            {
                keys[i] = -Vector3.Dot(positions[i], f); // ascending: farthest first
                order[i] = i;
            }
            Array.Sort(keys, order, 0, n);
        });
    }

    public void Dispose()
    {
        task?.ContinueWith(_ => { }).Wait(500);
        Buffer?.Release();
        Buffer = null;
    }
}
