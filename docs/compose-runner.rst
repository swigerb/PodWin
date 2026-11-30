Compose runner foundation
=========================

``ComposeRunner`` executes a valid ``ComposePlan`` through injected executor,
inspector, gate and delay ports. It does not construct an adapter, wire into the
application, or execute a plan in production. A plan remains a sensitive in-memory
CLI preview, not an SDK mapping or authorization; ``IsExecutionReady`` remains
false. The default or omitted gate denies before any port is called. A configured
gate must approve the exact plan and selected session before inspection, then
approve that same pair again immediately before the first executor call.

The runner preserves planner order and each dependency edge. The current planner
emits the short-form ``Started`` condition. The runner also models ``Healthy`` and
``CompletedSuccessfully`` so future planners can express readiness without
changing runner semantics. Step calls and dependency waits have separate timeouts;
all executor, inspector and gate calls receive cancellation tokens. Timeout and
user cancellation have distinct report outcomes.

Before each service, the inspector reads the named container. Missing containers
use ``Run``; stopped or successfully-completed containers use ``Start``; running
containers are skipped. Existing configuration mismatches add the stable
``ConfigurationDrift`` warning and do not silently replace a container. The
inspector's fingerprint must use ``ComposeConfigurationFingerprint`` over the
same normalized configuration arguments as the plan (the planned argument vector
after ``--session <name>``); fingerprints, like vectors, are sensitive in-memory
values and never belong in reports, logs or exceptions.
Unknown or unreadable state fails closed.

The report contains every planned service in execution order with an outcome and
stable failure code where applicable. Execution stops at the first failure,
timeout or cancellation; later services are ``NotAttempted``. There is no
rollback or cleanup port, so already-started services are left in place. If an
executor fails, times out or is cancelled, the report marks mutation as possibly
having occurred rather than claiming the service was not changed.

This is a Core/Compose-library foundation only. Production execution remains
disabled until an owner-held exact session is confirmed Running and the
production consent/ownership qualification is complete. It must not implicitly
boot a VM or select a default session. UI and production wiring remain future
work; no Docker API, Kubernetes or full Compose compatibility is
claimed.
