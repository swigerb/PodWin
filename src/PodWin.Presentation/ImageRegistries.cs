using PodWin.Core.RegistryLookup;

namespace PodWin.Presentation;

/// <summary>
/// The three registries that the Pull image dialog can search or look up. The app gives the dialog the real ones, which
/// make a request only when one of their methods is called. NativeSmoke gives it fakes that answer from memory and have no
/// network code at all. Only <see cref="ImagePickerViewModel"/> calls them, and only after the person allowed the registry.
/// </summary>
public sealed record ImageRegistries(IMcrRegistry Mcr, IDockerHubRegistry DockerHub, IQuayRegistry Quay);
