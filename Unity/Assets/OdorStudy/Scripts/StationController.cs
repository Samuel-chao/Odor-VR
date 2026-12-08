using System;
using UnityEngine;

namespace OdorStudy
{
    internal sealed class StationController
    {
        private readonly GameObject outlineA;
        private readonly GameObject outlineB;

        internal StationController(Transform stationsRoot, string name, string eventId, string pairedVersion)
        {
            Transform station = RequiredChild(stationsRoot, name);
            Name = name;
            View = RequiredChild(station, "View");
            EventId = eventId;
            PairedVersion = pairedVersion;

            if (eventId == null)
                return;

            EventAnchor = RequiredChild(station, "EventAnchor");
            Event = EventAnchor.GetComponent<GreenhouseEvent>();
            if (Event == null)
                throw new InvalidOperationException($"Missing event {eventId} at {name}/EventAnchor. Rebuild the scene.");

            outlineA = RequiredChild(RequiredChild(station, "PlantA"), "Outline").gameObject;
            outlineB = RequiredChild(RequiredChild(station, "PlantB"), "Outline").gameObject;
            ClearHighlight();
        }

        internal string Name { get; }
        internal Transform View { get; }
        internal string EventId { get; }
        internal string PairedVersion { get; }
        internal Transform EventAnchor { get; }
        internal GreenhouseEvent Event { get; }

        internal void Highlight(bool plantA)
        {
            outlineA.SetActive(plantA);
            outlineB.SetActive(!plantA);
        }

        internal void ClearHighlight()
        {
            if (outlineA != null)
                outlineA.SetActive(false);
            if (outlineB != null)
                outlineB.SetActive(false);
        }

        private static Transform RequiredChild(Transform parent, string child)
        {
            Transform result = parent.Find(child);
            if (result == null)
                throw new InvalidOperationException($"Missing greenhouse scene object {parent.name}/{child}. Rebuild the scene.");
            return result;
        }
    }
}
