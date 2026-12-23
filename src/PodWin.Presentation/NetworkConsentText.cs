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

    /// <summary>
    /// The review of one network to create: the session, the exact name and every option that is sent. It says what a
    /// network that isn't internal can reach.
    /// </summary>
    public static ConsentContent Create(IUiStrings strings, NetworkCreatePlan plan)
    {
        var request = plan.Request;
        var chosen = strings.GetString("NetworksCreateChosenByWslc");
        string YesNo(bool value) => strings.GetString(value ? "NetworksCreateYes" : "NetworksCreateNo");
        return new(
            string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksCreateConsentTitle"), request.Name),
            [
                new(strings.GetString("ConsentFieldSession"), plan.Session.Name),
                new(strings.GetString("NetworksCreateFieldNetwork"), request.Name),
                new(strings.GetString("NetworksCreateFieldDriver"), NetworkCreateRequest.Driver),
                new(strings.GetString("NetworksCreateFieldSubnet"), request.Subnet.Length > 0 ? request.Subnet : chosen),
                new(strings.GetString("NetworksCreateFieldGateway"), request.Gateway.Length > 0 ? request.Gateway : chosen),
                new(strings.GetString("NetworksCreateFieldInternal"), YesNo(request.Internal)),
                new(strings.GetString("NetworksCreateFieldIpv6"), YesNo(request.IPv6)),
                new(strings.GetString("NetworksCreateFieldOptions"),
                    request.Options.Count == 0 ? strings.GetString("NetworksCreateNone") : string.Join('\n', request.Options))
            ],
            strings.GetString(request.Internal ? "NetworksCreateExplanationInternal" : "NetworksCreateExplanationOpen"),
            strings.GetString("NetworksCreateConfirm"),
            strings.GetString("ShellDialogCancel"),
            ConsentTone.Informational);
    }
}
