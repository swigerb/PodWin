using System.Globalization;
using PodWin.Core;

namespace PodWin.Presentation;

public static class NetworkConsentText
{
    public static ConsentContent Remove(
        IUiStrings strings, NetworkListItem network, NetworkMutationPlan plan) => new(
        string.Format(CultureInfo.CurrentCulture,
            strings.GetString("NetworksDeleteTitle"), network.Name),
        [
            new(strings.GetString("NetworksDeleteFieldNetwork"), network.Name),
            new(strings.GetString("NetworksDeleteFieldId"), network.ShortId),
            new(strings.GetString("NetworksDeleteFieldDriver"), network.Driver),
            new(strings.GetString("ConsentFieldSession"), plan.Session.Name)
        ],
        string.Format(CultureInfo.CurrentCulture,
            strings.GetString("NetworksDeleteExplanation"), network.Name, network.ShortId),
        strings.GetString("NetworksDeleteConfirm"),
        strings.GetString("ShellDialogCancel"),
        ConsentTone.Caution);
}
