using UnityEngine;
public interface IElasticImageSurface
{
    ElasticImage.Region[] Regions { get; }
    Texture PreviewTexture { get; }
    Sprite PreviewSprite { get; }
    void RefreshGeometry();
}
