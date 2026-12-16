using System;
using System.Collections.Generic;
using UnityEngine;

namespace GraviSling.Structures
{
    /// <summary>
    /// Optional art kit: replace any graybox piece with one or more prefabs.
    /// Pieces without an entry keep using the procedural graybox version.
    /// Prefab pivots must follow the conventions documented on StructurePiece.
    /// </summary>
    [CreateAssetMenu(menuName = "Gravi-Sling/Structures/Structure Kit", fileName = "StructureKit")]
    public class StructureKit : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public StructurePiece piece;
            [Tooltip("One is picked per placement, deterministic from the seed.")]
            public GameObject[] variants;
            [Tooltip("Scale the prefab so its authored size matches the generator's piece size.")]
            public bool scaleToFit = false;
            [Tooltip("Piece-local size the prefab was modeled at (X = face width, Y = height, Z = depth). Used by Scale To Fit.")]
            public Vector3 authoredSize = new Vector3(20f, 14f, 20f);
            [Tooltip("Also build the graybox boxes (e.g. keep graybox colliders under a collider-less art prefab).")]
            public bool keepGraybox = false;
        }

        public List<Entry> entries = new List<Entry>();

        public bool TryGet(StructurePiece piece, int seed, out GameObject prefab, out Entry entry)
        {
            prefab = null;
            entry = null;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                if (e == null || e.piece != piece || e.variants == null || e.variants.Length == 0) continue;
                GameObject pick = e.variants[(seed & 0x7FFFFFFF) % e.variants.Length];
                if (pick == null) continue;
                prefab = pick;
                entry = e;
                return true;
            }
            return false;
        }
    }
}
