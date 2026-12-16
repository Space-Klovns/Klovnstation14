namespace Content.Server.MapText;

public sealed partial class MapTextSystem
{
    /// <summary>
    ///     Changes the text a map text shows, for every client; null shows its localised default again.
    /// </summary>
    public void SetText(Entity<MapTextComponent> mapText, string? text)
    {
        if (mapText.Comp.Text == text)
            return;

        mapText.Comp.Text = text;
        Dirty(mapText);
    }
}
