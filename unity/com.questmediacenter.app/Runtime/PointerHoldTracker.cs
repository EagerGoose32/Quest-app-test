using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace QuestMediaCenter
{
    /// <summary>Tracks whether a pointer is holding a slider, so playback doesn't fight the user's drag.</summary>
    public class PointerHoldTracker : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public bool IsHeld { get; private set; }
        public event Action Released;

        public void OnPointerDown(PointerEventData eventData) => IsHeld = true;

        public void OnPointerUp(PointerEventData eventData)
        {
            IsHeld = false;
            Released?.Invoke();
        }
    }
}
