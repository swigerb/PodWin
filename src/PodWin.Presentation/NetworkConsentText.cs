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

    /// <summary>
    /// The review of one container to connect to a network, or to disconnect from it: the session, both exact names and
    /// full IDs, the state, and the alias that is sent. It says what changes for the container: for a connect, what the
    /// network opens up (your network and the internet, or nothing beyond the network), for a disconnect which
    /// published ports may stop answering. That it loses its last network is the consequence line, above the long IDs.
    /// </summary>
    public static ConsentContent Attachment(IUiStrings strings, NetworkAttachmentPlan plan)
    {
        var request = plan.Request;
        var connect = request.Action == NetworkAttachmentAction.Connect;
        var none = strings.GetString("NetworksAttachNone");
        List<ConsentField> fields =
        [
            new(strings.GetString("ConsentFieldSession"), plan.Session.Name),
            new(strings.GetString("NetworksAttachFieldNetwork"), plan.NetworkName),
            new(strings.GetString("NetworksAttachFieldNetworkId"), request.NetworkId, true),
            new(strings.GetString("NetworksAttachFieldContainer"), plan.ContainerName),
            new(strings.GetString("NetworksAttachFieldContainerId"), request.ContainerId, true),
            new(strings.GetString("NetworksAttachFieldState"), plan.ContainerState)
        ];
        List<string> explanation = [strings.GetString(connect ? "NetworksConnectExplanation" : "NetworksDisconnectExplanation")];
        var consequence = "";
        if (connect)
        {
            fields.Add(new(strings.GetString("NetworksAttachFieldAlias"), request.Alias.Length > 0 ? request.Alias : none));
            // A container that is only on an internal network reaches your network and the internet once it joins an open one.
            explanation.Add(strings.GetString(plan.IsInternal ? "NetworksCreateExplanationInternal" : "NetworksCreateExplanationOpen"));
        }
        else
        {
            var ports = plan.PublishedPorts.Select(port => PortText(strings, port)).ToArray();
            fields.Add(new(strings.GetString("NetworksAttachFieldPorts"), ports.Length > 0 ? string.Join('\n', ports) : none));
            // Above the fields and not in the explanation: the two full IDs are long enough to push the explanation out of view.
            if (plan.IsLastNetwork)
                consequence = strings.GetString("NetworksDisconnectLastNetwork");
            if (ports.Length > 0)
                explanation.Add(string.Format(CultureInfo.CurrentCulture,
                    strings.GetString("NetworksDisconnectPorts"), string.Join(", ", ports)));
        }

        return new(
            string.Format(CultureInfo.CurrentCulture,
                strings.GetString(connect ? "NetworksConnectConsentTitle" : "NetworksDisconnectConsentTitle"),
                plan.ContainerName, plan.NetworkName),
            [.. fields],
            string.Join('\n', explanation),
            strings.GetString(connect ? "NetworksConnectConfirm" : "NetworksDisconnectConfirm"),
            strings.GetString("ShellDialogCancel"),
            connect ? ConsentTone.Informational : ConsentTone.Caution,
            consequence);
    }

    /// <summary>A published port as the review shows it: the host side first, then the container side.</summary>
    public static string PortText(IUiStrings strings, NetworkPublishedPort port)
    {
        var host = port.HostAddress.Length == 0
            ? port.HostPort
            : port.HostAddress.Contains(':')
                ? $"[{port.HostAddress}]:{port.HostPort}"
                : $"{port.HostAddress}:{port.HostPort}";
        return string.Format(CultureInfo.CurrentCulture, strings.GetString("NetworksAttachPortFormat"), host, port.ContainerPort);
    }
}
