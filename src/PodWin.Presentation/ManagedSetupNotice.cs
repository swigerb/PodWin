using CommunityToolkit.Mvvm.ComponentModel;
using PodWin.Core.Policy;

namespace PodWin.Presentation;

/// <summary>
/// Says first, on the setup card, that the organization turned off WSL containers, and withholds the session actions that
/// could not work. It names the policy and the administrator and never suggests a way around the policy.
/// </summary>
/// <remarks>
/// WSLc's answer wins. PodWin's own reading only explains early, before WSLc has answered: a refusal of WSLc counts even
/// where the reading says nothing, and an answer of WSLc outweighs a reading that says Blocked. No later reading changes
/// an answer, so the card never turns a refusal into a success or a success into a refusal. It asks again each time it
/// is applied, so it never keeps an old decision of its own.
/// </remarks>
public sealed partial class ManagedSetupNotice(ManagedPolicy policy, IUiStrings strings) : ObservableObject
{
    /// <summary>The sentence that takes the place of the first step's text while containers are blocked.</summary>
    public string Message => strings.GetString("ManagedSetupContainersBlocked");

    [ObservableProperty]
    public partial bool IsBlocked { get; private set; }

    /// <summary>Decides again from the latest reading and WSLc's latest answer, and says whether containers are blocked.</summary>
    public bool Update()
    {
        IsBlocked = Blocks(policy.Snapshot, policy.Answer);
        return IsBlocked;
    }

    public static bool Blocks(WslPolicySnapshot? snapshot, WslcContainersAnswer answer) => answer switch
    {
        WslcContainersAnswer.Refused => true,
        WslcContainersAnswer.Accepted => false,
        _ => snapshot?.Containers.State == WslPolicyState.Blocked
    };

    /// <summary>The text of the first step: the message while blocked, the step's own text otherwise.</summary>
    public static string Choose(bool blocked, string blockedText, string otherwise) => blocked ? blockedText : otherwise;

    /// <summary>
    /// The state of the first step, as the setup card applies it. While containers are blocked, a step that would be ready
    /// needs attention instead, so the card offers no action of a later step: no <b>Create session</b> that cannot work.
    /// A step that is still checking keeps checking, and a step that already needs attention keeps its own action.
    /// </summary>
    public static FirstRunPrerequisiteState Gate(FirstRunPrerequisiteState state, bool containersBlocked) =>
        containersBlocked && state == FirstRunPrerequisiteState.Ready ? FirstRunPrerequisiteState.NeedsAttention : state;
}
