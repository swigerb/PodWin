using PodWin.Core.RegistryLookup;

namespace PodWin.Presentation;

/// <summary>
/// The three registries that the Pull image dialog can search or look up, and that Check for updates asks. The app gives the dialog the real ones, which
/// make a request only when one of their methods is called. NativeSmoke gives it fakes that answer from memory and have no
/// network code at all. Only two view models call them: <see cref="ImagePickerViewModel"/> after the
/// person allowed the registry, and <see cref="ImageUpdatesViewModel"/> after the person chose Check in a dialog that names it.
/// </summary>
public sealed record ImageRegistries(IMcrRegistry Mcr, IDockerHubRegistry DockerHub, IQuayRegistry Quay);
