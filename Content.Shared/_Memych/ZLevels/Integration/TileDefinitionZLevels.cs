using Robust.Shared.Utility;

namespace Content.Shared.Maps;

public sealed partial class ContentTileDefinition
{
    /// <summary>
    ///     Allows light, weather and the z-level below to be seen through this tile.
    /// </summary>
    [DataField]
    public bool Transparent;

    /// <summary>
    ///     True for tiles that are holes rather than floors, e.g. <c>OpenSpace</c>. Z-physics ignores
    ///     such tiles as ground and as ceiling, so entities fall through them to the level below and
    ///     can rise through them from below.
    /// </summary>
    [DataField]
    public bool OpenSpace;

    /// <summary>
    ///     Whether a tile on a level above shields the z-levels below from weather.
    /// </summary>
    [DataField]
    public bool BlocksWeather;

    /// <summary>
    ///     Lip drawn below this tile's edge where it borders an opening into the z-level below.
    ///     Height of the texture is the lip thickness in pixels, width is 32 px per variant.
    /// </summary>
    [DataField]
    public ResPath VolumeSprite { get; private set; } = new("/Textures/_Memych/Tiles/Volume/default.png");
}
