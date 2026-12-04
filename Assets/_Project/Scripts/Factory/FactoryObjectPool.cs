using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Lightweight component pool used by conveyor visuals. No per-frame allocations once warm.
    /// </summary>
    public sealed class FactoryObjectPool<T> where T : Component
    {
        private readonly Stack<T> _available = new Stack<T>(32);
        private readonly List<T> _all = new List<T>(32);
        private readonly T _prefab;
        private readonly Transform _parent;
        private readonly Func<T> _factory;

        public int CountAll => _all.Count;
        public int CountInactive => _available.Count;
        public int CountActive => _all.Count - _available.Count;

        public FactoryObjectPool(T prefab, Transform parent, int prewarm = 0)
        {
            _prefab = prefab;
            _parent = parent;
            _factory = null;
            if (prewarm > 0)
            {
                Prewarm(prewarm);
            }
        }

        public FactoryObjectPool(Func<T> factory, Transform parent, int prewarm = 0)
        {
            _prefab = null;
            _parent = parent;
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            if (prewarm > 0)
            {
                Prewarm(prewarm);
            }
        }

        public void Prewarm(int count)
        {
            for (int i = 0; i < count; i++)
            {
                T item = CreateInstance();
                item.gameObject.SetActive(false);
                _available.Push(item);
            }
        }

        public T Get()
        {
            T item = _available.Count > 0 ? _available.Pop() : CreateInstance();
            if (!item.gameObject.activeSelf)
            {
                item.gameObject.SetActive(true);
            }

            return item;
        }

        public void Release(T item)
        {
            if (item == null)
            {
                return;
            }

            item.gameObject.SetActive(false);
            if (_parent != null && item.transform.parent != _parent)
            {
                item.transform.SetParent(_parent, false);
            }

            _available.Push(item);
        }

        public void Clear(bool destroyInstances = true)
        {
            if (destroyInstances)
            {
                for (int i = 0; i < _all.Count; i++)
                {
                    if (_all[i] != null)
                    {
                        UnityEngine.Object.Destroy(_all[i].gameObject);
                    }
                }
            }

            _all.Clear();
            _available.Clear();
        }

        private T CreateInstance()
        {
            T item;
            if (_factory != null)
            {
                item = _factory();
            }
            else
            {
                item = UnityEngine.Object.Instantiate(_prefab, _parent);
            }

            _all.Add(item);
            return item;
        }
    }
}
