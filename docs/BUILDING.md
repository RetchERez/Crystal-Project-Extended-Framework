# Building and authoring
By RetchERezzed

## Extended Framework

The independent route is Python 3.11+ on Windows with a .NET SDK, .NET Framework 4.8 Developer Pack, and Mono.Cecil supplied externally. framework/build_runtime.py currently pins compiler and Cecil paths to the tested developer toolchain (.NET SDK 9.0.319 compiler and SDK 6.0.428 Cecil net472 assembly). Adjust those toolchain constants for your installed equivalents before building; those dependencies are not vendored here. Native patcher project files also retain tested Cecil HintPaths that need local configuration.

Set CRYSTAL_PROJECT_GAME to your owned Crystal Project directory, and EXTENDED_FRAMEWORK_SIGNING_KEY to your own private RSA XML key located outside this checkout. The default signing-key path in the builder is a historical workspace path and is deliberately absent. Never rely on it and never commit a private key.

Generate a new author key with framework/sdk/pack.py keygen (run --help for current arguments), using an external private destination. For a launcher fork, replace framework/publisher-public.xml with the matching PUBLIC key, then build:

    python framework/build.py --framework-only

This route does not import or prepare Hollow Star. It builds the API, runtime, bootstrap, launcher, SDK, and a stock campaign manifest from supported-game-files.json. Stock manifest signing must use the private key matching the public key embedded in that fork. A new fork cannot sign packages as the original publisher. Keep its public trust identity distinct. General add-on authors should use their own SDK signing keys and the framework's publisher trust flow; do not ask for the original publisher's secret key.

Output goes beneath ignored work/. Do not run historic installer scripts as a player. The release launcher is the recommended installation route.

## Hollow Star source scope

prototype_v010/native_patch, encounter_patch, victory_cinematics, and rounded_terrain contain campaign-specific C# patcher/runtime source. prototype_v010/tools contains authored Python world and content tools. canon contains authored campaign data and media specifications. extension/build.py and its helpers are retained as historical campaign packaging dependencies, not the independent Framework implementation.

The combined framework/build.py route imports prepare_hollow_star.py. Its production pipeline depends on frozen private work/ checkpoints, prepared owned inputs, approved media and release evidence not present here. Running old base world builders is not equivalent to rebuilding the current release and can revert later campaign work. The public checkout therefore does not promise a fully reproducible Hollow Star v1.0 package. Use the verified release ZIPs to play.

Native probes and several tests require an externally prepared private runtime and the supported owned game. HOLLOW_STAR_RUNTIME configures the sanitized native bridge fixture and historical extension builder. Other tests may retain historical work/ assumptions; read them before running. Framework tests are in framework/tests; Workshop packaging tests are in framework/workshop/test_packaging.py. These are source tests, not portable CI claims. Never run CAudio native probes concurrently with a live game, since they share a global audio mapping.

The independent Framework build was rerun successfully from this sanitized checkout on December 2, 2026, using the documented local prerequisites and the publisher signing key supplied externally. No Hollow Star build or native suite was rerun from this checkout. The release notes report native checks performed on the release workspace, separately from repository sanitation.

See the [source map](../SOURCEMAP.md) for relocated campaign extension and audio tooling, local path assumptions, and optional media dependencies.
