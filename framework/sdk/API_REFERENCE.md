# Extended Framework author API reference

By RetchERezzed

API v1 loads signed campaign packages and compatible code add-ons into an isolated Crystal Project runtime. This reference describes the shipped source contract, not a promise of general gameplay editing facilities. Player setup, saves, rollback and the first package tutorial are in `HOW_TO_USE.txt` in the player release. This file belongs beside `pack.py` in the Author SDK.

## Start here

1. Install Windows x64, Python 3.9 or newer, the .NET Framework 4.8 Developer Pack and a .NET SDK with its Roslyn C# compiler. Players need the runtime prerequisites, not author compilers.
2. Compile `sample/HelloMod.cs` with `python build_sample.py --api ExtendedFramework.Api.dll`.
3. Create your own private/public key pair with `pack.py keygen`. Keep the private key outside all deliverable folders.
4. Edit a copy of `sample/project.json`, use a new package GUID and update every matching `Plugins/<GUID>/` path. Retain that GUID for later releases.
5. Pack against your owned supported game installation, import your public key locally, and inspect/prepare the package using the launcher. The full commands are in `HOW_TO_USE.txt`.

The supported owned input is Steam 1.7.1 / Windows 1.7.1.3 build 26982536. Packages bind exact owned-file SHA256 hashes. The packer can record your chosen inputs; successful packing alone does not certify a new game build. Build-specific engine work needs its own checks.

## Public C# contract

Reference the supplied `ExtendedFramework.Api.dll`. Namespace: `ExtendedFramework`. Target a Windows x64 .NET Framework 4.8 library. Do not include a replacement API or runtime DLL in your package. Internal launcher, runtime host and native menu implementation types are not add-on API entry points.

### IExtendedMod.Initialize(IModContext context)

The framework constructs the public, concrete `entryType` using its public parameterless constructor, then calls `void Initialize(IModContext context)`. Implement this interface on your entry class. `context` belongs to this package, identifies its profile directory, and supplies lifecycle events. Save it if later handlers need it. Subscribe during initialization and keep constructors and initialization short. Native content is not guaranteed ready here. There is no return value, unload method, disposal callback, save callback or shutdown event in API v1.

An exception from the constructor or `Initialize` fails the whole runtime startup. Catch expected optional-feature failures yourself, report them with `Log`, and leave the feature inactive.

### Every IModContext member

| Member | Type and meaning | Usage and limits |
| --- | --- | --- |
| `Id` | Read-only `string`. This package's stable manifest ID. | Use for diagnostics and identity. It is the package ID even when `packageType` is `plugin`. |
| `Title` | Read-only `string`. This package's display title. | Suitable for human-readable messages. Titles can change between releases and are not identifiers. |
| `ProfileDirectory` | Read-only `string`. An absolute directory already created for this package under the current profile's `Mods/<package-id>/`. | Store your own persistent settings/state here using standard .NET file APIs. It is a directory, not a save slot or an automatic save transaction. |
| `GameAssembly` | Read-only `System.Reflection.Assembly`. The actual selected game's entry assembly. | Reflection can inspect the selected engine. It is not a typed gameplay facade; private game names and signatures require your exact-build checks. |
| `ActiveMods` | Read-only `IReadOnlyList<ModInfo>`. Snapshot of the selected resolved packages, including packages without entry code. | Each record has identity, title and display version. It supplies no release sequence, publisher, direct instance access or messaging channel. Use manifest dependencies for minimum sequences. |
| `Log(string message)` | `void`. Appends a UTC timestamped line with this package's ID prefix to the profile log. | `message` is your diagnostic text. Use short, actionable messages; do not log secrets or user save contents. Avoid per-frame logging. Log write failures fall back to standard error. |
| `GameReady` | `event System.Action`. Parameterless notification after native content loading completes. | Subscribe with `+=`, unsubscribe your handler with `-=`. Dispatched once per runtime process, not once per save or new game. No event replay for late subscribers. |
| `Frame` | `event System.Action`. Parameterless native update callback. | Subscribe/unsubscribe as above. No delta-time argument or fixed-rate guarantee. No API guarantee that a save, battle, menu or player is currently available. |

### ModInfo

`ModInfo` is a sealed metadata class. `new ModInfo(string id, string title, string version)` stores the three supplied strings. It does not register or activate a mod and the constructor itself does not validate manifest identity. The framework provides validated active-package records through `ActiveMods`.

| Property | Meaning |
| --- | --- |
| `string Id { get; }` | Stable package ID, used to compare package identity. |
| `string Title { get; }` | Human-readable package title. |
| `string Version { get; }` | Display version text. It is not the numeric release `sequence`. Do not compare it as a minimum-sequence check. |

The properties have private setters in the implementation. Add-ons can read them but cannot change the framework's active package selection through them.

## Lifecycle, ordering and errors

1. The launcher verifies package signatures, publisher trust, exact owned inputs, dependencies, campaign restrictions and output ownership before assembling an isolated runtime.
2. Runtime startup validates the complete configuration and all declared entry/private helper assembly hashes before loading any plugin module. Modules load from the retained verified bytes. Duplicate or reserved assembly identities fail startup. Give your libraries unique assembly names even when file paths differ.
3. The runtime creates contexts and entry instances in resolved dependency order and calls `Initialize`. Dependencies precede dependents. Independent selected add-ons are resolved by canonical ID order; UI display order is not an override system.
4. Native content readiness triggers `GameReady` once. Native updates trigger `Frame`. The `Frame` dispatcher has no explicit ready gate; do not assume readiness solely because a frame arrived. Set your own flag in `GameReady` for work requiring content.
5. Each context invokes its subscribers in subscription order on the calling native lifecycle path, serially. Keep handlers short and nonblocking. There is no worker-thread scheduler, async game-thread marshalling or transaction API.

If a `GameReady` or `Frame` handler throws, the runtime logs `DISABLED <id>`, stops that context's remaining handlers and suppresses all future callbacks for that context for the process. This includes both events. Other contexts continue. This is callback isolation, not undo: changes already made by a faulty mod are not rolled back. There is no API to re-enable that context. Restart after correcting the cause.

### Small safe lifecycle example

This uses only actual API members and standard .NET APIs. It reads a setting after readiness and logs one update. The shipped `HelloMod.cs` is an even smaller buildable logging example.

```csharp
using System;
using System.IO;
using ExtendedFramework;

namespace ExampleNotes
{
    public sealed class NotesMod : IExtendedMod
    {
        public void Initialize(IModContext context)
        {
            bool ready = false;
            bool reported = false;
            context.Log("Initialized " + context.Title);
            context.GameReady += delegate
            {
                ready = true;
                string path = Path.Combine(context.ProfileDirectory, "notes.txt");
                try
                {
                    if (File.Exists(path))
                        context.Log("Existing notes setting found.");
                }
                catch (IOException error) { context.Log(error.Message); }
                catch (UnauthorizedAccessException error) { context.Log(error.Message); }
            };
            context.Frame += delegate
            {
                if (!ready || reported) return;
                reported = true;
                context.Log("Ready; selected packages=" + context.ActiveMods.Count);
            };
        }
    }
}
```

Use your own versioned data format when writing persistent files. Write through a temporary file and replace your own destination carefully if partial writes would lose data. The framework does not serialize plugin data, synchronize it with native save slots, migrate schemas or provide cloud synchronization. Do not write to framework control metadata or to another mod's directory.

## What API v1 provides

API v1 provides package context, lifecycle callbacks, assembly access, metadata, persistent storage location and logging. There are no general built-in functions for combat, party management, inventory, dialogue, world editing, cutscenes, voice playback, terrain rendering, input or UI widgets. A campaign may implement its own engine patches and gameplay helpers, which remain that campaign's contract. Loading a campaign does not make those helpers a portable Framework API.

## Project JSON reference

`pack.py` takes a project description and emits a signed schema 2 `.efmod`. All runtime paths use forward slashes. Local `file` paths resolve relative to the project JSON. Start with the shipped sample rather than constructing the signed manifest by hand.

| Field | Meaning and validation |
| --- | --- |
| `campaignId` | Stable hyphenated GUID for either package type. Use canonical lowercase text throughout the project. Generate a new one for your own package. |
| `packageType` | `campaign` or `plugin`. Exactly one campaign plus compatible plugins can be active. |
| `title` | Nonempty display text, at most 120 characters. |
| `version` | Nonempty display text, at most 40 characters. |
| `sequence` | Positive integer from 1 through 2147483647. Increase it for every changed release. This controls update/dependency/save guards independently of `version`. |
| `baseFiles` | List of owned relative paths needed in the assembled runtime. `Crystal Project.exe` is added automatically. Hashes are computed from `--game`; declare the owned dependencies your package actually needs. |
| `dependencies` | Optional list of `{ "id": "OTHER-PACKAGE-GUID", "minSequence": 1 }`. At most 128 unique entries; no self-dependency. Missing compatible dependencies or cycles reject the loadout. |
| `conflicts` | Optional unique package GUID list, excluding this package. The loadout is rejected when a declared conflicting package is selected, regardless of selection order. |
| `supportedCampaigns` | Optional unique campaign GUID list. Nonempty restricts selection to those campaigns. Empty or omitted means no declared restriction; it is not evidence of universal testing. |
| `entryAssembly` | Authored DLL output `Plugins/<this-package-GUID>/Name.dll`. Required for plugins. Campaigns can omit it along with `entryType`. |
| `entryType` | Fully qualified, case-sensitive public concrete `IExtendedMod` type name, with a public parameterless constructor. Supply both entry fields or neither. |
| `outputs` | Required list of 1 through 1021 output records. Runtime destinations must be unique, including across active packages. Plugins keep all outputs in `Plugins/<their-GUID>/`. |

Each output record has:

| Field | Meaning |
| --- | --- |
| `path` | Runtime destination relative to the isolated runtime, not the owned install. |
| `file` | Local authored source input relative to project JSON. Keep it outside the owned game and save/profile folders. |
| `kind` | `file`, `delta` or `world`, described below. |
| `source` | Required only for `delta`: exact owned relative source path listed in `baseFiles`. The executable is included in base files automatically. |

`file` stores original authored bytes. Raw native world/database `.dat` destinations are forbidden for this kind. Matching raw owned files are rejected even when renamed. Include referenced helper DLLs as separate authored `file` outputs under your plugin's directory; do not include the framework API.

`delta` computes a patch against the exact owned `source`. It must reuse some bytes of that source. Only a campaign delta can target `Crystal Project.exe`. It is not a promise that any modified binary is safe, compatible or legally distributable.

`world` encodes an original entity-free native voxel world into a compressed geometry recipe. Destination must be `Content/Worlds/<name>.dat`. The packer rebuilds it with the loader's recipe implementation and hashes the rebuilt result. Reconstruction can normalize archive structure; its hash need not equal the original authoring archive. The parser/recipe support does not establish game collision semantics or make stock worlds distributable.

Payloads are limited to 512 MiB each and reconstructed outputs to 1 GiB each. Manifest size is limited to 4 MiB. Recipe-specific bounds are documented below. The packer rejects traversal, alternate streams, reserved Windows names, symlinks/junctions, duplicate destinations, saves, private RSA material and framework/profile controls. Those safeguards do not prove arbitrary asset provenance; audit rights and licenses yourself.

## Resolution, profiles and trust

Dependencies select the highest available satisfying sequence. Competing publishers for the same dependency or selected package ID are rejected. Declared conflicts, unsupported campaigns, different hashes for the same owned input and two packages owning the same destination all fail selection. There is no last-wins file override order. A campaign can depend on plugins, but a loadout cannot silently pull in a second campaign.

Profiles are keyed by campaign and the selected resolved package IDs, not just the visible campaign title. Changing the add-on set selects a different persistent profile. A normal update retaining IDs uses that set's existing profile, subject to release sequence and publisher guards. These guards prevent automatic downgrade and different-publisher takeover; they do not migrate incompatible save data. Keep IDs and signing keys stable and document your own compatibility policy.

The `.efmod` ZIP contains only `manifest.json`, `manifest.sig`, `publisher.xml` and declared `payload/*` entries. The generated manifest has `schema=2`, `extensionMinVersion=2` and `apiVersion=1`. It includes project metadata, owned-file hashes and output descriptors. Each descriptor records `path`, `kind`, `source`, `payload`, reconstructed `sha256`/`bytes`, and `payloadSha256`. The signature covers the exact manifest bytes using RSA SHA256 PKCS#1 v1.5; payload hashes bind the content. Editing a signed archive requires rebuilding and signing a new release.

Public key import grants permission to run that publisher's signed code under the user's account. Signatures establish integrity and publisher identity, not a sandbox or a safety review. Share public keys and checksums. Never upload private keys, user profiles, owned executables, bulk stock data, third-party Workshop content or unlicensed media.

## SDK command reference

Run author commands from the delivered Author SDK. Paths below are illustrative and do not identify a real installation or publisher.

```powershell
python build_sample.py --api ExtendedFramework.Api.dll
python pack.py keygen --private ../author-private.xml --public ../author-public.xml
python pack.py --project sample/project.json --game 'D:/Games/Crystal Project' --key ../author-private.xml --out ../Hello.efmod
```

| Command or option | Meaning |
| --- | --- |
| `build_sample.py --api PATH` | Required existing API reference. Compiles `sample/HelloMod.cs` as an x64 .NET Framework library with warnings treated as errors. |
| `build_sample.py --out PATH` | Optional DLL output. Defaults to `sample/build/HelloMod.dll`. If changed, update the project's `file` field. |
| `pack.py keygen --private PATH --public PATH` | Creates a new 3072-bit RSA XML pair. Paths must differ and neither may exist. Creates parent directories. |
| `pack.py --project PATH` | Required project JSON input. |
| `--game DIRECTORY` | Required owned game root, read for input hashes/delta bases and raw-copy checks. The packer does not write into it. |
| `--key PATH` | Required private RSA XML used for signing. Keep outside package source and deliverables. |
| `--out PATH` | Required `.efmod` output outside the owned game. Writes a staged ZIP, then replaces the destination after success. Prints SHA256, CRC32 and byte count. |

Use `--help` with each script for its argument parser. Commands return 0 on success and 1 for handled failures. Prefer `pack.py` to calling its lower-level functions directly.

`build_sample.py.main()` parses `--api` and `--out`, invokes the compiler and returns the process exit status. The sample's `HelloMod.Initialize(IModContext context)` subscribes to both events, logs readiness, and logs only its first frame. It changes no game state.

### pack.py Python functions

These are author-tool implementation helpers, not in-game API members. They may raise validation, IO, XML or subprocess errors. Paths are `pathlib.Path` where file operations are performed.

| Function | Parameters, return and purpose |
| --- | --- |
| `guid(value)` | GUID string. Validates the hyphenated format and returns lowercase canonical text. |
| `positive(value, label)` | Integer and error-label string. Returns the value if it is a positive signed 32-bit integer; rejects booleans. |
| `safe_path(value)` | Runtime path string. Rejects unsafe segments/Windows characters and returns the original validated string. |
| `runtime_path(value)` | Runtime path string. Applies `safe_path` plus save, secret and framework-control restrictions; returns the string. |
| `regular(path)` | Local path. Returns a resolved absolute `Path`, rejecting symlink/junction path components. |
| `tools()` | No arguments. Returns the signer helper path; uses an available helper or compiles the standalone C# sources. May create `build-tools/`. |
| `public_key(private)` | Private key `Path`. Returns UTF-8 public RSA XML bytes containing Modulus/Exponent only. Requires a private key for signing. |
| `keygen(private, public)` | Two new local paths. Creates private/public key files and prints a notice; returns `None`. |
| `authored_file(path, game, private)` | Source, owned-game root and private-key paths. Rejects forbidden locations/private RSA content. Returns `(resolved_path, bytes)`. |
| `package(project_path, game, private, output)` | Four paths. Validates/builds/signs a package and prints its digest; returns `None`. |
| `main()` | Parses process arguments, runs key generation or packaging, returns exit status. |

### helpers.py functions and configuration

Standalone helpers are used when the repository build module is absent. `DOTNET` selects the `dotnet` executable; `REF` locates .NET Framework 4.8 reference assemblies; `ASSEMBLIES` is the required reference-name tuple; `CSC` is the discovered Roslyn compiler path. These are author build configuration values, not a player API.

| Function | Parameters, return and purpose |
| --- | --- |
| `_compiler()` | No arguments. Searches installed .NET SDKs and returns the newest discovered compiler `Path`, with a fallback path. Internal discovery helper. |
| `run(args)` | Argument sequence, passed without a shell. Runs a process with a 120-second timeout, returns captured standard output, raises on nonzero status. |
| `compile_cs(output, sources)` | Output path and C# source paths. Builds an x64 .NET Framework helper executable with required references and warnings as errors; returns `None`. |
| `sha(data)` | Bytes. Returns lowercase SHA256 hex. |
| `digest(path)` | File `Path`. Returns `{sha256, crc32, bytes}`; CRC32 is eight hexadecimal digits. |
| `engine_delta(original, target)` | Original and target bytes. Returns `(patch_bytes, copied_byte_count)` in the loader's delta format. Ownership and manifest checks belong to `package`. |
| `geometry_recipe(path)` | Authored native-world path. Requires an empty entity index. Returns `(compressed_recipe_bytes, statistics)` with chunks, slices, charts and `original_geometry=False`. That field is a tool marker, not an ownership certification. |

### Native recipe helper

`CrystalProjectExtension.WorldRecipe.Build(byte[] recipe, string output)` consumes raw-deflate recipe bytes and writes a new native world file. `output` must not exist. It returns `void`, and throws on invalid input. `pack.py` invokes it through the signer helper for verification; it is not part of `ExtendedFramework.Api.dll`.

The builder bounds configuration to 65536 bytes, chunks to 10000, X/Z chunk coordinates to 0 through 255, layers to 32 per chunk with IDs 0 through 31, and each layer to exactly 4096 words. It rejects duplicate coordinates/layers, bad runs and trailing data. Compressed chunk payload is bounded to 256 MiB. Chart entries are limited to 20000, safe unique `map/` names to 1024 bytes, and each chart to 65536 bytes.

The standalone `BuildSigner` executable supports `key PRIVATE PUBLIC`, `sign PRIVATE MANIFEST SIGNATURE`, and `world RECIPE OUTPUT`. It returns 0 on success or 1 with a standard-error message. `Files.Relative(string root, string name)` is the internal helper's path validator: it returns a bounded absolute path after rejecting traversal/unsafe names. Neither type is a supported plugin entry point. Do not bypass `pack.py` package validation with these lower-level commands.

### _voxel_world.py inspection utility

This is a low-level native-file inspection helper, not a world design editor. Voxel packing and coordinate semantics are not fully established by this parser. It does not certify native loading, visuals, movement or collision.

| Member | Parameters and result |
| --- | --- |
| `WorldVoxelData(p)` | Reads a native world file path and validates outer version/index boundaries. Raises on unsupported/malformed structure. |
| `chunk_bytes(x, z)` | Chunk index coordinates. Returns the stored compressed chunk bytes; unknown coordinates raise a lookup error. |
| `chunk_zip(x, z)` | Returns a `ZipFile` view of that chunk. Close it or use a `with` block. |
| `slice_values(x, z, y)` | Chunk coordinates and numeric layer ID. Returns `(13-byte header, tuple of 4096 uint32 words)` after checking slice layout. |
| `info()` | Returns world name, whole-file SHA256, chunk count/ranges, compressed size, configuration and index-text byte count. |
| `make_voxel_test_copy(x, z, y, linear_index, new_id, output)` | Writes a separate test file changing only the selected word's lowest byte. `linear_index` is 0 through 4095; `new_id` is 0 through 255. Refuses the source path. Returns a change report with `verified_parse=True` and `game_tested=False`. Use a new disposable destination: an existing other output can be overwritten. |
| `main()` | CLI parser/inspection entry point. Prints file info and optional chunk/voxel reports. |

Parsed instance attributes are `path` (source `Path`), `full` (complete source bytes), `zip` (outer archive), `name` (world record entry), `raw` (world record bytes), `config` (UTF-8 configuration text), `index_text` (entity/index bytes), `count_pos`, `index_start`, `index_end`, `data_start` (byte offsets), `count` (chunk count), `index` (`(x,z)` to `(offset,size)` mapping), `payload_start_marker` and `payload_size` (recorded boundaries). Treat these as inspection implementation details. Mutating them does not save a world. `Y_SLICE` is the regex matching `y<number>.dat` layer names.

CLI: `python _voxel_world.py WORLD_FILE`. Optional `--inspect-chunk X Z` lists slices and low-byte frequencies. `--probe-voxel X Z Y LINEAR_INDEX` reads a word. Add `--change-to-voxel-id ID --output NEW_FILE` only to create a separate local test copy. Never package stock world copies or assume a byte change has proven gameplay semantics.

## Diagnostics and release checks

Use the launcher `--list --report PATH` to inspect accepted packages and rejection diagnostics. Add `--trust-key PUBLIC_XML` only for a publisher you intend to trust. Use repeated `--package PATH` for local packages and `--game DIRECTORY` for an owned installation not discovered automatically. `--campaign GUID --mods GUID,GUID` selects a loadout; `--prepare-only --headless` validates/assembles it without starting the game. `--mods ''` explicitly selects no add-ons. `--manage` opens the optional author picker. Normal players use the native New Game > Mods > Apply flow.

`active-mods.json` in the prepared runtime records the selected loadout. The active profile's `Logs/extended-framework.log` records initialization and callback errors; its `Mods/<package-id>/` holds per-mod data. Capture the first startup error rather than only its later symptoms. A `DISABLED` line means a callback threw; fix that cause before restarting.

Before sharing a release, verify package contents, signature, reconstructed outputs and provenance. Test on the supported owned build with the intended campaign/add-on set. The source SDK suite exercises signatures, deltas, recipes and the real API through fixtures; it does not prove a full live playthrough or universal gameplay compatibility. Never remove version/publisher metadata to work around a rejected profile.
