namespace Content.Server._KS14.Extraction.Hub;

/// <summary>
///     Marks a pacifism <see cref="KsHubPacificationSystem"/> gave a mob for standing in the extraction hub, so that
///         only that pacifism is lifted when the mob leaves, and one from anywhere else is left alone.
/// </summary>
[RegisterComponent, Access(typeof(KsHubPacificationSystem))]
public sealed partial class KsHubPacifiedComponent : Component;
