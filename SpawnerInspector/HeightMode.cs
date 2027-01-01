namespace SpawnerInspector
{
    // Where the spawn zone overlay's flat plane is drawn, as the sidebar's "Draw at height"
    // setting reads it: the player's own lowest point, the terrain, the spawner's own height, or
    // the lowest / the highest built structure standing in the spawner's column.
    internal enum HeightMode
    {
        Player,
        Terrain,
        Spawner,
        LowestStructure,
        HighestStructure,
    }
}
