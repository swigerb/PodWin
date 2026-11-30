Compose compatibility matrix
============================

This matrix describes parsing and non-authorizing preview planning. It does not
describe Compose execution or Docker Engine/API compatibility. ``Applied`` means
the setting is represented in the preview; ``Warned`` means it is retained with a
parser diagnostic; ``Blocked`` means no preview steps are returned; ``Ignored``
applies only to inert ``x-`` extensions.

.. list-table::
   :header-rows: 1

   * - Compose setting
     - Disposition
     - Diagnostic codes
     - Behavior
   * - Project resolution
     - Blocked
     - ProjectNotResolved
     - Planning requires successful explicit project-file resolution.
   * - Empty services mapping
     - Blocked
     - EmptyProject
     - An empty services mapping parses but cannot produce a preview.
   * - Runtime capability context
     - Blocked
     - UnavailableCapability
     - The client version and container-create capability must be reviewed and available.
   * - image
     - Applied
     - ExpectedNonemptyText, InvalidServiceConfiguration
     - A nonempty image is required and is passed as the image argument.
   * - container_name
     - Applied
     - ExpectedNonemptyText, InvalidServiceConfiguration, MissingContainerName, DuplicateContainerName
     - Each service needs a unique explicit container name.
   * - network_mode
     - Applied
     - UnsupportedKey, UnsupportedNetworking
     - The parser retains and warns about this planner-level key; only the explicit value none is represented, while missing or other values block planning.
   * - user, working_dir
     - Applied
     - ExpectedNonemptyText, InvalidServiceConfiguration
     - Validated values are passed as user and working-directory arguments.
   * - command
     - Applied
     - ExpectedStringOrList, ExpectedStringList, InvalidServiceConfiguration, UnsupportedCommand
     - An absent command inherits image CMD; a nonempty argument list is passed as argv. String and empty commands block.
   * - environment
     - Applied
     - ExpectedEnvironmentMappingOrList, ExpectedEnvironmentValue, ExpectedNonemptyText, InvalidEnvironmentName, UnsetEnvironment, InvalidServiceConfiguration
     - Resolved non-null values are passed; explicitly unset values block rather than inherit the host environment.
   * - env_file
     - Applied
     - ExpectedEnvironmentFilePath, ExpectedBoolean, ExpectedNonemptyText, EnvironmentFileMissing, UnsafeEnvironmentFilePath, EnvironmentFileUnreadable, EnvironmentFilesTooLarge, TooManyEnvironmentFiles, InvalidEnvironmentFile, UnsupportedEnvironmentFileFormat, UnsupportedEnvironmentFileOption, UnsupportedMultilineEnvironmentValue, UnsupportedEnvironmentEscape, InvalidServiceConfiguration
     - Only explicitly selected, resolved files contribute environment values; optional missing files are skipped. Invalid names inside these files produce InvalidEnvironmentFile, not InvalidEnvironmentName.
   * - depends_on short list
     - Applied
     - UnsupportedKey, UnsupportedDependencySemantics, InvalidDependencies, MissingDependency, DependencyCycle
     - The parser retains and warns about this planner-level key; a short list supplies startup order only. Long-form conditions and options are unsupported; dependencies must exist and be unique and acyclic.
   * - hostname, domainname, restart
     - Blocked
     - ExpectedNonemptyText, UnsupportedServiceField
     - These typed service fields have no preview mapping.
   * - entrypoint
     - Blocked
     - ExpectedStringOrList, ExpectedStringList, UnsupportedServiceField
     - Entrypoint overrides are not mapped.
   * - Unknown root or service keys (parse stage)
     - Warned
     - UnsupportedKey
     - Unknown keys are retained in the YAML nodes and reported without echoing their names or values.
   * - Unknown root keys (planning stage)
     - Blocked
     - UnsupportedRootKey
     - Any unknown root key other than networks and volumes blocks the entire preview.
   * - networks (top-level)
     - Applied
     - UnsupportedKey, UnsupportedNetworkResource, UnsupportedNetworkExternal, UnsupportedNetworkDriverOptions
     - The parser warns on this planner-level key. Simple named definitions create project-scoped resources with the bridge driver; external resources, driver options, and other shapes block the entire preview. Services still require network_mode: none and cannot reference these resources.
   * - volumes (top-level)
     - Applied
     - UnsupportedKey, UnsupportedVolumeResource, UnsupportedVolumeExternal, UnsupportedVolumeDriverOptions
     - The parser warns on this planner-level key. Simple named definitions with no driver or the Compose ``local`` driver create project-scoped resources using WSLc's ``guest`` driver; null definitions (which Compose treats as defaults), external resources, driver options, and other shapes block the entire preview. Every declared resource is planned even when unused; service volume mounts remain unsupported.
   * - Unknown service keys (planning stage)
     - Blocked
     - UnsupportedServiceKey
     - Any unknown service key blocks the entire preview.
   * - x- extensions
     - Ignored
     - —
     - Extensions are retained but inert, produce no diagnostic, and have no preview effect.
   * - Other root and service settings
     - Blocked
     - UnsupportedRootKey, UnsupportedServiceKey
     - Other unmapped root settings and service-level networks/volumes, ports, build, deploy, profiles, secrets, configs, health checks, and other settings block planning.

Parser diagnostic codes
-----------------------

Every parser code below fails parsing or project resolution; no partial document
is returned. ``UnsupportedKey`` is the exception: it is a warning on a retained
key; the planner handles top-level networks/volumes and blocks unknown
root/service keys.

.. code-block:: text

   ExpectedBoolean
   ExpectedEnvironmentFilePath
   ExpectedEnvironmentMappingOrList
   ExpectedEnvironmentValue
   ExpectedMapping
   ExpectedMergeMapping
   ExpectedNonemptyText
   ExpectedSingleDocument
   ExpectedStringList
   ExpectedStringOrList
   InputTooLarge
   InterpolationTooDeep
   InterpolationTooLarge
   InvalidEnvironmentFile
   InvalidEnvironmentName
   InvalidInterpolation
   InvalidYaml
   InvalidYamlCharacter
   MissingServices
   NestingTooDeep
   RequiredVariable
   TooManyEnvironmentFiles
   UnsupportedEnvironmentEscape
   UnsupportedEnvironmentFileFormat
   UnsupportedEnvironmentFileOption
   UnsupportedInterpolation
   UnsupportedKey
   UnsupportedMultilineEnvironmentValue
   UnsupportedYamlTag
   UnsafeEnvironmentFilePath
   UnsafeProjectRoot
   UnsetVariable
   YamlAliasCycle
   EnvironmentFileMissing
   EnvironmentFileUnreadable
   EnvironmentFilesTooLarge

Planner diagnostic codes
------------------------

Every distinct planner code is listed in the settings table above. Each blocks the
entire preview and suppresses all steps.

Update ``ComposeCompatibilityMatrix`` and this document together, then run
``dotnet test tests\PodWin.Core.Tests\PodWin.Core.Tests.csproj -c Release``.
The compatibility contract test verifies that this file exactly matches
``ComposeCompatibilityMatrix.RenderRst()``; it does not regenerate the document.
