using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;


namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public class AsyncQueue<T>
    {
        private readonly ConcurrentQueue<T> _queue = new ConcurrentQueue<T>();
        private readonly SemaphoreSlim _semaphore = new SemaphoreSlim(0);

        // PUSH
        public void Push(T item)
        {
            _queue.Enqueue(item);
            _semaphore.Release();
        }

        // POP (Asynchronously waits until an item is pushed)
        public async Task<T> PopAsync(CancellationToken cancellationToken)
        {
            await _semaphore.WaitAsync(cancellationToken);

            if (_queue.TryDequeue(out var item))
            {
                return item;
            }

            return default;
        }

        internal void Clear()
        {
            while (_queue.TryDequeue(out _)) { }
            while (_semaphore.CurrentCount > 0)
            {
                _semaphore.Wait(0);
            }
        }

        public int Count => _queue.Count;
    }


}