# HAIRS Workflow and CI Integration

This guide describes how to use HAIRS for day-to-day code review, declaration assurance, and CI/CD automated gates.

---

## 1. File Review Workflow

The file review engine tracks whether an entire file was reviewed by a human at a specific content hash.

### Recording a Review

1. Open and inspect the file.
2. Record the decision under `.hairs-review/<path>.review.json`.
3. Commit the review JSON along with the code changes.
4. When file content changes, HAIRS marks the review as `Stale`. Reverting to the exact previous content restores freshness automatically.

The CLI reports on these records but has no command that writes one yet ([roadmap](review-wizard-roadmap.md#milestone-5--review-whole-files-and-supply-chain-assets)). Until then, use the `Hairs` library:

```csharp
using Hairs;
using Hairs.Storage;

string root = Directory.GetCurrentDirectory();
string path = "src/CoreEngine/TaxService.cs";
var store = new ReviewStore(new FileSystemHairsStorage(root));

FileReview review = (await store.ReadAsync(path)).Value!;
byte[] content = await File.ReadAllBytesAsync(Path.Combine(root, path));
await store.WriteAsync(review.WithDecision(ReviewStatus.Reviewed, "EB", content, DateTimeOffset.UtcNow));
```

Pass the file's bytes, not its text. A review of decoded text never matches a file that is not valid UTF-8.

The record names the reviewer, the time and the content that was reviewed:

```json
{
  "version": 1,
  "file": "src/CoreEngine/TaxService.cs",
  "status": "reviewed",
  "reviewer": "EB",
  "reviewedAt": "2026-12-29T19:44:45Z",
  "reviewedContentHash": "sha256-nlf:<64 hex characters>"
}
```

The hash starts with `sha256-raw:` for a file that is hashed byte for byte, such as a binary. [How files are hashed](concepts.md#file-content-hash-sha256-nlf-and-sha256-raw)

`status` is `in-review`, `reviewed`, `question` or `needs-change`. A record can also hold notes, which are attached to a piece of code or to the whole file.

### Running File Review Audits in CI

From the repository root:

```powershell
# Compute repository coverage report (Markdown and JSON)
hairs coverage --root . --markdown coverage.md --json coverage.json

# Fail if any changed files have stale reviews
hairs check --root . --changed changed-files.txt --fail-on-stale
```

Options:
- `--root <path>`: The base directory of the repository or component.
- `--extensions <list>`: Comma-separated extensions to count as source. Defaults to `.cs`.
- `--changed <path>`: For `check`, a list of changed files or directories to verify (e.g. from `git diff --name-only`). If the list file does not exist, every file is checked.
- `--fail-on-stale`: For `check`, exits with code 1 if a reviewed file has changed since its review, cannot be read or has no usable hash in its record, or if a file is marked as needing a change. Open questions do not fail the check; `hairs list` shows them.
- `--minimum <0-100>`: For `coverage`, exits with code 1 below this percentage of reviewed files.

### Files the Numbers Leave Out

`coverage`, `check` and `list` skip generated files (`*.g.cs`, `*.generated.cs`, `*.Designer.cs`, `*AssemblyInfo.cs`, `*.AssemblyAttributes.cs`), linked directories, and these directories at any depth: `bin`, `obj`, `.git`, `.vs`, `node_modules`, `artifacts`, `packages` and `.hairs-review`. They also skip `acid/`, `css2/`, `svg/`, `tests/wpt/` and `tests/octane/`, which appear to come from the project HAIRS was split from.

These lists are built in, and the reports do not mention what they skip. If your own source sits in a directory with one of these names, it is missing from the percentage.

---

## 2. Supply Chain Integrity Review Workflow

The supply chain engine audits all files that define how the software is built, packaged, and provisioned with dependencies.

### Auditing Supply Chain Assets

```powershell
# Generate Supply Chain markdown audit report and JSON inventory
hairs supply-chain --root . --markdown supply-chain.md --json supply-chain.json

# Enforce supply chain review gate in CI
hairs supply-chain --root . --fail-on-stale --minimum 100
```

### Reviewing Supply Chain Changes

When a dependency is updated in `Directory.Packages.props`, or a workflow step is modified in `.github/workflows/`:
1. `hairs supply-chain` lists the asset as `Reviewed` but no longer fresh. An asset nobody has reviewed is `Unreviewed`.
2. An engineer inspects the PR/diff and verifies the dependency hash and workflow integrity.
3. The review is [recorded](#recording-a-review) under `.hairs-review/<path>.review.json` and committed with the change.
4. CI verifies that all supply chain assets are reviewed and fresh before allowing a release.

`--fail-on-stale` exits with code 1 if any asset is unreviewed, still in review, stale, unreadable, or marked with a question or a needed change. Run it on a clean checkout before the build, because build output below `vendor/` or `third_party/` counts as an asset too. If shell scripts are stale only on Windows, [check them out with LF](concepts.md#file-content-hash-sha256-nlf-and-sha256-raw). `--minimum` exits with code 1 below a percentage of verified assets. [Which files are assets, and what the gate does not catch yet](concepts.md#supply-chain-integrity-review).

---

## 3. Declaration Code Assurance Workflow

Declaration assurance provides unit-level confidence tracking directly inside source code.

### Step 1: Configuration Opt-In

Create a `hairs.config.json` at the component or repository root:

```json
{
  "schema": 1,
  "component": "CoreEngine",
  "projects": [ "src/CoreEngine/CoreEngine.csproj" ],
  "artefacts": {
    "report": "CODE-ASSURANCE.md",
    "humanReview": "HUMAN_REVIEW.md",
    "manifest": "hairs.manifest.json"
  },
  "spdx": {
    "copyright": [ "2026 Contributor Name" ],
    "license": "Apache-2.0"
  }
}
```

The [configuration reference](#configuration-reference) below lists every property.

### Step 2: List Unannotated Units

Discover all C# units that lack assurance blocks:

```powershell
hairs assurance list --root . --json unannotated.json
```

The list gives each unit's name and `fingerprint`, which the next step needs. `--all-units` includes exempt and annotated units. `--files <list>` restricts the run to the paths in a file, and `--strict` makes it fail when one of those paths is not covered. Without a `hairs.config.json`, `list` guesses the product projects and says so.

### Step 3: Insert AI Assessments

Assess the unannotated units with an AI model or tool according to the assurance rubric, and format the results into an assessments JSON file (e.g. `assessments.json`):

```json
{
  "schema": 1,
  "component": "CoreEngine",
  "assessments": [
    {
      "file": "src/CoreEngine/TaxService.cs",
      "unit": "CoreEngine.TaxService.CalculateTax(decimal)",
      "fingerprint": "DEC0201741F58396D47354E0B7CEE9F7DB1AD45C94747C8D1EBE72EE8E5C4DCE",
      "origin": "AI",
      "ip": "Low",
      "security": "Low",
      "resources": 1
    }
  ]
}
```

- `fingerprint` is the value `list` printed for the version that was assessed. If the code has changed since, the entry is refused.
- `security` of `High` or `Critical` needs a `falsifiedIf` sentence. Below that, leave it out.
- `spec`, `cs` and `cl` are optional.
- To exempt a unit instead, give only `file`, `unit` and `"exempt": "<reason>"`.

Then insert the assessments. Add `--dry-run` to see the result without writing:

```powershell
hairs assurance insert --root . --assessments assessments.json
```

This inserts blocks in the source with `// Hairs-Human: PENDING`:

```csharp
/// <summary>Calculates tax rate.</summary>
// Hairs-AI:           Origin=AI; IP=Low; Security=Low; Resources=1; Fingerprint=TBF
// Hairs-Human:        PENDING
public decimal CalculateTax(decimal amount) => amount * 0.2m;
```

### Step 4: Generate Artifacts & Fingerprints

Fill in the structural fingerprints and generate the summary reports:

```powershell
hairs assurance generate --root .
```

This updates:
1. File headers (with summary counts and SPDX banner).
2. `CODE-ASSURANCE.md` (detailed markdown assurance report).
3. `HUMAN_REVIEW.md` (human review status record).
4. `hairs.manifest.json` (machine-readable inventory of units, files and excluded files with their fingerprints).

`--dry-run` lists the files that would change. `generate` does not replace a report or record that it did not write, unless you pass `--adopt`.

### Step 5: Human Review & Signature

A human reviewer inspects the unit and signs the human line. Fingerprints have 64 characters. Here and below, they are shortened:

```csharp
// Hairs-AI:           Origin=AI; IP=Low; Security=Low; Resources=1; Fingerprint=DEC020…
// Hairs-Human:        EB
public decimal CalculateTax(decimal amount) => amount * 0.2m;
```

Then run `hairs assurance generate`, and commit both changes together. It binds the signature to the current fingerprint:

```csharp
// Hairs-Human:        EB; Fingerprint=DEC020…
```

If the method body is later modified, the fingerprint changes, and HAIRS automatically flags the unit as `STALE`. The next `generate` rewrites the line to `STALE; Previous=EB@DEC020…`.

Sign only after `generate` has filled in the machine fingerprint. An alias next to `Fingerprint=TBF` is refused, because nothing says which version was approved. If the code changes between `generate` and the signature, the signature becomes `STALE` instead of being bound.

The line is only text, so anybody can write a name there. To find out who did, [list the reviewers](#who-wrote-a-signature).

### Step 6: Pruning Obsolete Annotations

If the rubric or configuration changes (e.g., constants become exempt as named values):

```powershell
hairs assurance prune --root .
```

`prune` removes obsolete blocks and below-High criteria whose human line is `PENDING`, leaving human-signed lines untouched. Run `generate` afterwards to update the headers and artifacts.

### Review Wizard

The wizard covers steps 3 to 5 for a whole component, one declaration at a time. Run these commands from the configured component root:

```powershell
hairs review wizard --preview
hairs review wizard --prepare
hairs review wizard --review
hairs review wizard --finalize
```

Pass exactly one mode per run. Pass `--root <dir>` to work from another directory. `--review` and `--finalize` also accept `--configuration`, `--platform` and `--target-framework`, because some [reference checks](#deterministic-verification) depend on the build.

**Preview and prepare.** Both accept `--assessments <file.json>` in the same format as `assurance insert`, and every entry needs a fingerprint. Preparation generates the configured artifacts and saves the review queue in `.hairs-wizard/session.json`. If preparation stops before the session is saved, rerun `--prepare` with the same assessment file. The wizard recognizes matching annotations already written and completes the remaining artifacts and session. Once a session exists, `--prepare` leaves it alone; add assessments with `assurance insert` and resume the review.

**Review.** For each declaration, approve it, record a finding or a question, defer it, or open the file in an editor. Approval needs an assessment, and findings and questions need notes. Each answer is saved at once, so you can stop at any point and run `--review` again to resume. Use `--revisit` for findings, questions and deferred items. `--editor <program>` names the editor. The wizard waits for that program to exit before it rescans, so choose one that keeps running while the file is open.

With a [verification policy](#deterministic-verification), the review starts with everything that stops the check, including contradictions in declarations that are already signed or exempt. Below each declaration, the wizard shows what matches its reference, what does not and why, and whether a release still needs a signature there. It also says if no catalog has an entry for an import or a constant.

**Finalize.** Finalization checks each approval against the current declaration, signs matching approvals, regenerates the artifacts, and reports the regular assurance check and the release check separately. It exits with code 0 only when the release check passes too and no finding or question is open, so expect code 1 while other units are still pending. If a declaration needs another review, resume the session and then rerun finalization. If a write fails, address the reported file error and rerun finalization. The wizard recognizes matching signatures already on disk.

The session file is local working state, and the only place where findings, questions and notes are kept. Keep it while the review is active, and leave `.hairs-wizard/` out of version control. When the component configuration changes, resume the review to rebuild the queue and review the affected scope again before finalizing.

The wizard signs only what was approved in its session. An alias that someone typed into the source by hand stays unbound until `assurance generate` runs.

### Who Wrote a Signature

With a list of reviewers in `hairs.config.json`, `assurance check` no longer accepts every name:

```json
"reviewers": [ "octocat", { "alias": "EB", "github": "example-account" } ]
```

Each entry is a GitHub account, or an alias with its account. For every signature, the check looks for the commit that wrote it and asks GitHub who signed that commit. If it was not the account of the reviewer, the check fails with `J13`. The report from `--json` lists every signature with its commit. If the component has a [verification policy](#deterministic-verification), the commit with its current content has to be signed by the reviewer that the policy names.

**Reviewers sign their commits.** GitHub explains how to [set up a key](https://docs.github.com/en/authentication/managing-commit-signature-verification). Choose one that asks for a password or a touch, because otherwise an AI agent on the same computer can sign as well. Then commit your decisions with:

```bash
git commit -S
```

**The check needs the whole history and the GitHub CLI.** In a workflow:

```yaml
permissions:
  contents: read
steps:
  - uses: actions/checkout@v7
    with:
      fetch-depth: 0
  - run: hairs assurance check --root .
    env:
      GH_TOKEN: ${{ github.token }}
```

If the history is incomplete or GitHub does not answer, the check fails. On a computer without a network, `--offline` leaves the question out, and the output says so. Reading the history takes about 20 seconds for 17,500 commits.

**Commit the whole fingerprint.** The wizard writes it. If you wrote only your alias, run `generate` before you commit. An alias alone proves nothing, because a later merge or rebase can put it above other code.

**What counts.** One signed commit of the reviewer has to write the alias and the whole fingerprint above the code that has this fingerprint. After that, anybody can move the code or rename the file. The signature also stays valid if the reviewer replaces the key later, because GitHub keeps the result.

**What does not count:**
- A commit that nobody signed. All commits that GitHub writes with "Rebase and merge" are like that.
- A commit that GitHub signed itself. That happens with an edit on the website and with "Squash and merge". It is no proof, because a program with the reviewer's token can do the same. Use "Create a merge commit" for pull requests with signatures.
- A merge commit, even one of the reviewer. Git can combine a signature from one branch with code from another one.
- A commit whose author and committer have different mail addresses. That happens if the reviewer takes over the commit of somebody else, for example with a rebase or a cherry-pick.
- A commit that brings code along with a signature that was there before, in another file or in an older commit. A copy and a revert do that.
- A signature that somebody took back later. That is every commit that removes it and leaves the code. If another declaration with the same text still has it, it stays valid.

**To repair a signature,** write `PENDING` on its line and commit that. Then sign again, run `generate`, and commit with your key. If the commit is only on your computer, it is enough to sign it now:

```bash
git commit --amend --no-edit --reset-author -S
```

To repair the approval of a policy, remove the file in one commit, and bring it back in a signed one.

**What it does not find:**
- Whether an account belongs to a person. List only people.
- What you sign without looking. If you squash the commits of other people on your computer, the new commit is yours, and it confirms every signature in your name that it writes. The same goes for a commit that you take over if it names you as its author, and anybody can write your name there.
- A signature on a copy. If two declarations have the same text, a signature for one of them is valid for the other.
- A change of the list itself. In a pull request, the configuration comes from the pull request as well. `hairs supply-chain` lists the file, so a change needs a review.

HAIRS does not read versions of a file with more than 2 MB, and it gives up on one after 10 seconds. It does not confirm a signature that depends on such a version.

### Updating From Six Characters

Until `0.1.0-preview.4`, a fingerprint had only the first six characters. Other code with the same six is found in seconds, so they do not prove what somebody signed. After the update, such a signature does not count for a release, and `assurance check` reports it. `migrate` completes it if the Git history shows that the code is still the one that was signed:

```powershell
hairs assurance migrate --root . --dry-run
hairs assurance migrate --root .
hairs assurance generate --root .
```

- It needs the whole history. In a shallow clone, run `git fetch --unshallow` first.
- It prints each signature that it completes, with the first commit that has it and the author of that commit. If that commit is a squash, look closer, because the history does not show what was signed before it.
- If somebody exchanged the code for other code with the same six characters, the line becomes `STALE`, and the output names the commit. Look closely at how that happened. The same goes for a version that HAIRS cannot read.
- It leaves a signature alone that is not committed yet. Commit it and run `migrate` again.
- If the component [lists its reviewers](#who-wrote-a-signature), each of them has to commit the result for their own signatures, even if they signed the older commits. `git add --patch` picks the lines. Read them before, because the commit confirms all of them. If somebody else has committed the result already, revert that commit first.
- A declaration with a preprocessor directive inside has another fingerprint now, because different code had the same one. Its signature becomes `STALE`.

Everybody who works on a component has to update at the same time. An older version takes the whole fingerprint for another version of the code, and `generate` would then mark the signatures as `STALE`. A review session of the wizard has to be finalized with the version that prepared it.

### Migrating Broiler Annotations

HAIRS was split from the Broiler project, whose annotations used other markers. In a component configured with `hairs.config.json`, rename them with:

```powershell
hairs assurance migrate --root . --dry-run
hairs assurance migrate --root .
```

This changes `// Broiler-AI:`, `// Broiler-Human:` and `// Broiler-Falsified-If:` comments to their `// Hairs-*` form and keeps everything after the marker, signatures included. It also [completes signatures with six characters](#updating-from-six-characters). Text inside string literals is left alone. Run `hairs assurance generate` afterwards.

### Configuration Reference

`hairs.config.json` sits at the component root. Paths are relative to it and use `/`. Unknown properties are errors, except `$comment`. If the file is missing, the CLI also accepts the older name `assurance.config.json`.

| Property | Default | Meaning |
|---|---|---|
| `schema` | | Format version. Must be `1`. |
| `component` | Directory name | Name used in reports. |
| `projects` | Required | The `.csproj` files whose sources are covered. |
| `exclude` | None | Globs to leave out, each a string or `{ "glob", "reason" }`. A glob without `/` matches file names in any directory. The manifest records the content of each excluded file, so that a change to it is noticed. It leaves out files in `bin` and `obj` directories and outside the component, also behind links, and everything in `external` mode. |
| `excludeBuildOutputAtAnyDepth` | `true` | Also leave out `bin` and `obj` directories below the top level of a project. |
| `mode` | `"owned"` | `"external"` if another tool writes the annotations. HAIRS then only reads them. |
| `exemptionPredicate` | `"strict"` | `"owning-component"` exempts more code. See [exemptions](concepts.md#exemptions). |
| `namedValues` | `"reviewed"` | `"watched"` exempts constants, enums and literal handle values. The manifest still tracks them. |
| `criteriaBelowHigh` | `"permitted"` | `"refused"` reports a `Hairs-Falsified-If` line on a unit below `High`. |
| `closedToEscapeHatch` | None | Assemblies in which `EXEMPT=<reason>` is not allowed. |
| `forbidDirectives` | `false` | `true` reports every preprocessor directive in a covered file. |
| `preprocessorSymbols` | .NET 10 symbols, `DEBUG`, `RELEASE`, `TRACE` | Symbols defined while scanning. |
| `forgeryVocabulary` | `"narrow"` | `"strict"` widens the wording that counts as an imitated header. |
| `adrDirectory` | `docs/adr` | Where `Spec=ADR-0004` must match a file such as `0004-title.md`. |
| `artefacts` | `CODE-ASSURANCE.md`, `HUMAN_REVIEW.md`, `hairs.manifest.json` | Paths of `report`, `humanReview` and `manifest`. |
| `spdx` | | `copyright` lines and `license` for generated headers. Needed by every command that generates or checks them. |
| `spdxOverrides` | None | Other `copyright` and `license` values for files that match a `glob`. |
| `regenerateCommand` | `hairs assurance generate` | The command that generated files tell readers to run. |
| `manifestComment` | Built in | Replaces the manifest's `$comment` lines. |
| `verificationPolicy` | None | Policy file that turns on [deterministic verification](#deterministic-verification). |
| `reviewers` | None | Who may sign: GitHub accounts, or `{ "alias", "github" }`. Turns on the check of [who wrote a signature](#who-wrote-a-signature). |

---

## 4. CI/CD Release Gates

HAIRS integrates into continuous integration via deterministic exit codes and GitHub Actions workflow commands.

### Consistency Check Gate

Verifies that all annotations parse cleanly, fingerprints match actual ASTs, and generated files are up to date:

```powershell
hairs assurance check --root .
```

- Returns `0` if all files and manifests are clean and consistent.
- Returns `1` if violations are found (e.g. unannotated code units, modified generated files, stale fingerprints).
- Returns `2` for a usage or configuration error.
- Emits GitHub Actions workflow commands (e.g. `::error file=...::`). `--annotation-limit <n>` caps them per rule, and `--annotation-prefix <path>` adds the component's directory when the workflow runs from a parent.

### Strict Release Gate

Checks release evidence for every relevant code unit:

```powershell
hairs assurance check --root . --release
```

- Enforces rule `J11`: Each relevant unit needs a current human sign-off or qualifying deterministic evidence under the component's approved policy.
- All consistency checks still apply. Stale human decisions require human review.

### Deterministic Verification

Human reviewers remain accountable for release approval. Human review uses
expert judgment to approve code and its use. AI review provides probabilistic
assessments. Deterministic verification checks explicitly defined properties
against fixed rules and reference data, so reviewers can audit the procedure
once and reuse it across declarations.

Use primary sources such as SDKs, headers, normative specifications and ABI
definitions (tier 1), or official derived sources such as vendor metadata,
bindings and documentation (tier 2). Independent implementations are tier 3.
Blogs, forums and AI output are tier 4. The built-in ruleset requires tier 1 or
2. Record the version and the precise location of each fact. Check source
lineage when multiple references appear to agree.

1. Add `"verificationPolicy": "verification.json"` to `hairs.config.json`.
2. Create a versioned reference catalog from a reviewed upstream source. For
   Windows, HAIRS can [draft it](#draft-the-entries). For
   example, a hypothetical specification that defines a limit of 42 could
   use this catalog in `references.json`:

   ```json
   {
     "schema": 1,
     "reference": "Example format specification",
     "version": "2.0",
     "tier": 1,
     "entries": [
       {
         "file": "src/Format/Constants.cs",
         "assembly": "Format",
         "subject": "Format.Constants.MaxItems",
         "scope": "literal-constant-declaration",
         "locator": "Section 4.2, MaxItems",
         "declaration": "public const int MaxItems = 42;"
       }
     ]
   }
   ```

3. Use `hairs assurance list --root . --all-units` to confirm the subject
   name. Create the policy below in `verification.json`. All paths are
   relative to the component root and use `/`. Links and paths that leave the
   root are refused.

   ```json
   {
     "schema": 1,
     "reviewer": "Reviewer Name",
     "rulesetVersion": "1.3.0",
     "verifierFingerprint": "",
     "references": [
       { "file": "references.json", "fingerprint": "" }
     ]
   }
   ```

   A catalog has one source, version and tier for all its entries, so use a
   catalog of its own for each source. A policy with a single catalog can also
   name it with `referenceFile` and `referenceFingerprint`.

4. Run `hairs assurance check --root .` to obtain the observed fingerprints.
   Until they are pinned, the check fails with `J12` and names them. The
   designated reviewer must fully review the
   verifier, rules, allowed scope, source selection and catalog mapping
   before pinning the fingerprints. The verifier fingerprint covers the
   HAIRS CLI, HAIRS library and Roslyn assemblies. Changes to a catalog,
   ruleset version or verifier require renewed approval, and the check fails
   until it is given.

   The verifier fingerprint belongs to one set of binaries. Building the same
   commit in another directory gives another fingerprint, because each assembly
   embeds the full path of its symbol file. Use the same published
   `Hairs.Cli` version for the review and for CI. When you build from source,
   set `ContinuousIntegrationBuild=true` in the environment for both builds,
   which removes the path, and use the same SDK version.

   A fingerprint of a catalog, or of a file that a catalog pins, is the SHA-256
   of its bytes. Git can change the line endings of a text file on checkout, so
   HAIRS accepts the same text with LF and with CRLF. It shows the fingerprint
   of the LF version.
5. Protect policy and reference changes through human-reviewed repository
   controls and run a trusted HAIRS build in CI. The reviewer field records
   who approved the policy. If the configuration
   [lists its reviewers](#who-wrote-a-signature), the check finds out whether
   the approval comes from them. Otherwise, repository review has to do that.
   `hairs supply-chain` lists the policy, its catalogs and the files they pin,
   so each of them needs a current review. It finds them through the
   configuration in the component root, not through one that you pass to the
   check with `--config`.
   Archive the JSON check report alongside the release evidence.

#### Scopes and Results

Each catalog entry names one of seven scopes:

| `scope` | What is compared | A match can satisfy `J11` |
|---|---|---|
| `literal-constant-declaration` | A constant, with the C# declaration in the entry | Yes |
| `native-api-declaration-syntax` | A `DllImport` method, with the C# declaration in the entry | No |
| `win32-constant` | A constant, an enum, a GUID or handle made of literals, or the [slot number](#slot-numbers) of a COM method, with [Windows metadata](#compare-constants-enums-and-guids-with-windows) | Only for a constant with the same name and type |
| `win32-pinvoke` | A function that is imported with `LibraryImport` or `DllImport`, with [Windows metadata](#compare-imports-with-windows) | No |
| `win32-com-interface` | The ID, the base and the methods of a COM interface, with [Windows metadata](#compare-com-interfaces-with-windows) | No |
| `win32-struct` | A struct that is not part of an import or an interface, with [Windows metadata](#compare-structs-and-delegates-with-windows) | No |
| `win32-delegate` | A delegate for a function or a method of Windows, with [Windows metadata](#compare-structs-and-delegates-with-windows) | No |

The ruleset `HAIRS.CSharp.Declaration` compares what a declaration means, not
how it is written:

- **Constants** are compared by type, name and value, so `0x2A` equals `42`. A
  value can consist of literals, operators, casts and built-in types, for
  example `-1`, `1 << 3` or `int.MaxValue`. A value that uses other code, a
  constant with an attribute, a value that depends on a line break of the file,
  and a file with `#if` or `#define` are incomplete.
- **`DllImport` methods** are compared by library, entry point, options, return
  value and parameters. Qualified names, the order of attributes, stated
  defaults and parameter names make no difference. Text is compared by its
  encoding, whether `CharSet` or `MarshalAs` states it, and a `bool` by its
  size. `LibraryImport` methods are incomplete. Two parameters of the same type
  can be swapped without a difference, so check their order yourself. For
  Windows, use the `win32-pinvoke` scope, which does not rely on a hand-written
  reference.

A match can satisfy J11 for a pending constant whose security and IP risks are
both assessed `None` or `Low`. It covers only that declaration. Its uses,
containing types and surrounding logic follow their own review paths. A constant
of type `nint` or `nuint` always needs a person, because other code can give
these names another meaning. If several catalogs have an entry for a constant,
all of them have to match.

Every entry gets one of four results. Each compared property has a result of its
own.

| `result` | Meaning | What happens |
|---|---|---|
| `passed` | Everything that was compared matches | A constant can count for a release, see above |
| `failed` | The code contradicts the reference | The check fails with `J12`, even if the declaration is signed or exempt |
| `incomplete` | HAIRS could not compare or judge everything. The output says why | A person decides |
| `ambiguous` | Several declarations or catalog entries match | A person decides |

A property fails only if both sides state something that cannot be true at the
same time, such as two values, or two parameters of different size. What only one
side states is incomplete. So are another accessibility, another type for
the same number, and a pointer to bytes where the reference has another pointer,
because bytes often stand for memory of any content. In an entry with a C#
declaration, so is what depends on other code, such as an alias or a constant as
the library name.

`J12` also reports the following, because the comparison would otherwise stop
without anyone noticing:

- **A policy that cannot be applied**, for example after a HAIRS update, until a
  person approves the new verifier. Nothing is compared then. The message names
  each fingerprint that is out of date and its current value.
- **A pinned file that is missing or has changed.** The checks that need it are
  incomplete.

`assurance check` ends its list with the number of imports, COM interfaces, structs,
delegates and constants that no catalog mentions. GUIDs and handles made of literals
count as constants. A struct or a delegate counts only if the code says that it is for
other code than C#, for example with `StructLayout` or `UnmanagedFunctionPointer`. The
JSON report names them in `withoutReference`. It also
records the scope, catalog, locator, result, compared properties and SHA-256 of
the scanned source text, and in `runtime` the .NET version, which the verifier
fingerprint does not cover. For a COM interface, `slots` says which method is where.

`assurance status` counts the results, and the [review wizard](#review-wizard)
shows them for each declaration. The generated reports only say that there is a
policy, because a result can depend on the machine. Source annotations and generated
human-review counts continue to record human decisions only.

#### Compare constants, enums and GUIDs with Windows

The metadata of the Windows SDK contains more than 150,000 constants and 16,000
GUIDs. An entry with the scope `win32-constant` names the place of one of them,
and HAIRS reads the value there, so nobody has to copy it into the catalog.
First [save and pin the metadata](#pin-windows-sdk-metadata-and-documentation).

```json
{
  "file": "src/Interop/UiaNative.cs",
  "assembly": "Interop",
  "subject": "Interop.UiaNative.UiaItemStatusPropertyId",
  "scope": "win32-constant",
  "locator": "Windows.Win32.UI.Accessibility.UIA_PROPERTY_ID.UIA_ItemStatusPropertyId",
  "win32": {
    "metadata": {
      "file": "references/Windows.Win32.winmd",
      "version": "<NuGet package version>",
      "fingerprint": "sha256:<lowercase hex>"
    },
    "metadataType": "Windows.Win32.UI.Accessibility.UIA_PROPERTY_ID",
    "member": "UIA_ItemStatusPropertyId"
  }
}
```

| Declaration | The entry names | Compared |
|---|---|---|
| A constant | An enum or an `Apis` class in `metadataType`, and the constant in `member` | Name, value and type |
| A `static readonly` handle: `nint`, `nuint`, `IntPtr` or `UIntPtr` | The same | Name, value and type |
| A `static readonly Guid` | The same, or only an interface or class in `metadataType` | Name and value |
| An enum | Only the enum in `metadataType` | Size, and the name and value of each member |
| An enum that Windows has under another name or as single constants, such as `WM` | The enum or an `Apis` class in `metadataType`, and in `members` each member that HAIRS does not find there | The same, but the size only for an enum |
| The [slot number](#slot-numbers) of a COM method, such as `VtblSetTransform = 30` | The interface in `metadataType`, and the method in `member` | Name and number |
| An enum of slot numbers, such as `DXGISwapChainVTbl` | Only the interface in `metadataType` | The name and number of each member |

- **Values** have to be equal. Another integer type makes no difference, because
  a `#define` in C has no type. The same bytes with another sign are incomplete,
  for example `0x80070005` for `-2147024891`. So is text that differs only in its
  case or in how it writes a GUID.
- **Names** have to be equal, apart from case and underscores. An equal value
  alone does not show that the right constant was meant, because a third of all
  constants share theirs with another one in the same place. The C# name can
  leave out the start of the Windows name up to an underscore, so `Close` fits
  `WM_CLOSE`. It cannot leave out words such as `NO`, and it must not be the name
  of a constant with another value anywhere in the metadata. The class around a
  constant completes a single word. `VK.DELETE` therefore means `VK_DELETE`, and
  not `DELETE`, which is an access right. A name with an underscore is complete
  without it, as in `Key.MOD_SHIFT`. For a GUID, words such as `IID` and `CLSID`
  can be left out, but the ID of an interface never fits a class. Any other name
  is incomplete.
- **Enum members** are found by their names. They can leave out the name of the
  enum and the words that all its Windows members share, so `On` fits
  `ToggleState_On`. Name the others in `members`, for example
  `"members": { "All": "DEVICE_STATEMASK_ALL" }`. As in this case, the Windows name
  can be a constant beside the enum, in the `Apis` class of its namespace. A
  constant anywhere else needs its full name, for example
  `Windows.Win32.UI.Controls.Apis.WM_MOUSELEAVE`. Members that only Windows has are
  not reported, and `None = 0` needs no counterpart if Windows has no zero.
- **Processors** can differ. A few enums have other values on ARM64 than on x64.
  Select one with `--platform`. The metadata describes 64-bit Windows. A few
  constants, such as `MEMORY_ALLOCATION_ALIGNMENT`, have another value on x86, and
  it does not say so.

A matching constant counts for a release under the conditions above, unless one of
these is true:

- Its type differs from the one in the metadata. A handle or a pointer is an
  `nint` there, so a `const int` with its value does not count.
- Its name leaves something out, or can also stand for a Windows constant with
  another value. For a single word, this includes longer names. `XBUTTON1`, for
  example, can be short for `VK_XBUTTON1`.
- The metadata has it only for some processors, or `--platform` is `x86`.
- Its file contains `#if`. HAIRS then reads the code of the
  [selected build](#symbols-and-project-files).

Enums, GUIDs, handles and slot numbers always need a signature, unless they are exempt.
The ID on a COM interface is compared
[with the rest of the interface](#compare-com-interfaces-with-windows).

##### Slot numbers

Some code calls a COM method without an interface in C#, only by its slot. That is the
place of the method in the table of the interface. With a wrong number, the code calls
another method. If the number is a constant, its entry names the interface and the method:

```json
"metadataType": "Windows.Win32.Graphics.Direct2D.ID2D1RenderTarget",
"member": "SetTransform"
```

- **The number** is counted from 0, and the methods of the base come first. For almost every
  interface, these are the three of `IUnknown`. If the number is wrong, the output says which
  method the code would call. If your code counts from another method or in bytes, move the
  entries to `unrelated`.
- **The name** of the constant has to contain that of the method. There can be a word for the
  table or for the interface before it, and a word such as `Slot` or `Index` after it. So
  `VtblSetTransform`, `IDXGISwapChain_Present` and `PresentIndex` fit. For a property,
  `SetName` fits `put_Name`, and `Name` fits `get_Name` and `put_Name`.
- **An enum of slots** names only the interface. Each member needs the name and the number of
  a method, except for `None = 0` and the number of all slots, such as `Count = 18`. If a
  name can mean several methods, say which one in `members`, for example
  `"members": { "Name": "put_Name" }`.
- **Several methods can have one name,** such as `CreateDeviceContext` in `ID2D1Device1` and
  in its base. If HAIRS cannot tell which one is meant, the result is incomplete, and the
  output shows the parameters of each. Then name the slot in the entry:
  `"member": "slot[4]"`.

HAIRS does not see a number that stands in the call itself, such as `vtbl[30]`. It also cannot
tell whether the object really has this interface.

#### Compare imports with Windows

A wrong import still compiles. Only when it runs, it reads or writes memory in the
wrong place. An entry with the scope `win32-pinvoke` names the function in the
metadata:

```json
{
  "file": "src/Interop/NativeMethods.cs",
  "assembly": "Interop",
  "subject": "Interop.NativeMethods.CloseHandle(nint)",
  "scope": "win32-pinvoke",
  "locator": "Windows.Win32.Foundation.Apis.CloseHandle",
  "win32": {
    "metadata": {
      "file": "references/Windows.Win32.winmd",
      "version": "<NuGet package version>",
      "fingerprint": "sha256:<lowercase hex>"
    },
    "metadataType": "Windows.Win32.Foundation.Apis",
    "entryPoint": "CloseHandle"
  }
}
```

HAIRS applies the rules of .NET to the import and compares what Windows gets:

- **The library.** A name without an extension stands for a `.dll`. The metadata
  names one library for each function. Another one is incomplete, because it can have
  the function as well.
- **The name of the function.** `LibraryImport` only looks for the name in the code. So
  `SendMessage` is a contradiction, because Windows calls the function `SendMessageW`.
  `DllImport` can add the letter by itself, depending on `CharSet` and `ExactSpelling`.
- **The calling convention,** as on x86, where `Winapi` stands for `StdCall`. The other
  processors have only one.
- **The last error.** The metadata says for which functions the documentation mentions
  `GetLastError`. If `SetLastError` differs, the result is incomplete, because it only
  matters if code reads the error. [An entry can settle this](#settle-the-last-error).
- **The result and the parameters.** Their number has to agree, and each one has to take
  up the same bytes. Two parameters that have exchanged their names from Windows are a
  contradiction. It is incomplete if Windows writes a value that the code does not take
  over, or reads one that the code declares as `out`.
- **The length of an array,** if the code names a parameter for it. It has to be the one
  that Windows uses.
- **A function that Windows calls.** A delegate or a function pointer needs the calling
  convention, the result and the parameters that Windows expects, also as a field of a
  struct. A delegate cannot get or return a `SafeHandle`, and an array needs its length. It
  is incomplete if the code returns a number that Windows ignores, or if a value does not
  reach the code or does not come back to Windows.

.NET refuses some declarations, and then every call throws an exception. HAIRS reports these
as contradictions as well. Examples are an abstract `SafeHandle` as a result, a span or an
`int?` with `DllImport`, a generic delegate, a `StringBuilder` in a struct, and a union where
a `string` or a delegate shares its place with a number.

| The metadata has | Passes | Is incomplete | Fails, for example |
|---|---|---|---|
| A number or an enum | A number or an enum of the same size, with either sign | A `bool` | A number of another size, a `float` |
| `BOOL` | An `int`, a `bool` with four bytes | | A `bool` marked `U1` |
| A handle, `LPARAM` or any pointer | `nint`, `void*`, a `SafeHandle` | `long`, which fits only pointers of eight bytes | `uint`, except on x86 |
| A pointer to a number | A pointer, a reference, an array or a span with numbers of the same size | `byte*`, because bytes can be anything | `out long` for a `uint*` |
| Text | Text of the same kind, or a pointer to its characters | `byte*` for a `PWSTR` | A `string` that becomes a `PSTR` for a `PWSTR` |
| A struct | A struct with the same layout | The cases below | A struct of another size |
| An object | An object with the same interface, as [for COM](#compare-com-interfaces-with-windows) | An object without an ID | The ID of an unrelated interface |

The two attributes have different rules, and HAIRS follows those of the one in the code:

| | `LibraryImport` | `DllImport` |
|---|---|---|
| The name | As it is | Also with `A`. With `CharSet.Unicode`, first with `W` |
| `bool` without an attribute | Incomplete | `BOOL`, which has four bytes |
| `string` without an attribute | What `StringMarshalling` says | `PSTR`, or `PWSTR` with `CharSet.Unicode` |
| `char` without an attribute | Two bytes with `StringMarshalling.Utf16` | One byte, or two with `CharSet.Unicode` |
| `StringBuilder` | Incomplete | Text of the same kind as a `string` |
| An array of structs | Windows works on the array itself | Windows gets a copy. Without `[Out]`, the code does not see what it writes |
| The fields of a struct | Stay as they are, so a `bool` has one byte | Are converted. A `bool` has four bytes, and text depends on the `CharSet` of the struct |
| A class with a layout | Incomplete | A pointer to its fields |
| An interface | Needs `GeneratedComInterface` | Needs `ComImport` |
| `PreserveSig = false` | Does not exist | .NET checks the `HRESULT`, and the method returns the last parameter. That cannot be a struct other than `DateTime` |

If the project uses `DisableRuntimeMarshalling`, `DllImport` hands over everything as it
is. It refuses references, strings, `SafeHandle`, `HandleRef` and `SetLastError` then, so
these fail.

**Structs** are compared by their size and by the bytes that each field covers, also
behind a pointer. HAIRS reads fixed buffers, `InlineArray`, `ByValArray` and `ByValTStr`.
It also compares what the fields lead to: text, functions, objects and other structs. In the
output, `layout[8]` stands for the field at byte 8.

A struct may nest its fields in another way. It may leave out an alternative of a union, as
.NET's own `NativeOverlapped` does for `OVERLAPPED`. Next to a number, it may name the parts
of it, such as the bytes of a color. But it is a contradiction if the fields cover only a part
of a number, or if one field reaches from a number into the middle of the next.

Two fields of the same size can change places without a trace in the layout. Only their names
show it, in the output as `layout[8].name`. It is a contradiction if names from Windows have
changed places among each other, or if at least two have moved by the same distance. Two fields
of a nested struct, such as `x` and `y` of a `POINT`, count as one for that. C# often leaves out
the small letters at the start of a name, and what all fields of a struct begin with. So `Flags`
stands for `dwFlags`, and `Comment` for `usri1_comment`. Names of your own say nothing, so check
the order of such fields yourself.

These cases are incomplete:

- The same bytes have fields of another size or kind, or the struct names the padding.
- A field also covers bytes that Windows does not use, because they can have any content.
- A single name from Windows is in another place. It can be the same by accident.
- In a union, the field with the same name has another type in Windows, and only another
  alternative fits.
- A field is a tuple, or the struct has `LayoutKind.Auto`. .NET orders such fields by itself. If
  the runtime has to hand over the struct, it throws an exception, so this is a contradiction.
- A field is missing. A struct can leave one out only if it states its size or its offsets
  with `StructLayout`. Otherwise, somebody may have forgotten it.
- The struct is shorter, but begins like the one in Windows. That can be right if Windows
  has a field for the size, such as `cbSize`, or if the parameter is a plain pointer.
- The struct is longer, but begins like the one in Windows. For the elements of an array, this
  is a contradiction, unless Windows has a field for the size.
- One element of an array stands for several in Windows, such as a `RECT` for two points. That
  is right if the code counts those of Windows.
- Windows ends the struct with a list of any length, and the C# struct leaves it out. To
  declare more than the one element in the metadata is fine.
- Windows writes the struct, and it has a `string` in C#. .NET releases every such text after
  the call, also one that belongs to Windows.
- The metadata has the struct for ANSI text, such as `DEVMODEA`, although the function has no
  letter in its name, and the code fits only one of the two. The metadata often names that
  one, also where Windows uses UTF-16. The same is true for a few interfaces, such as
  `IShellLinkA`.

**Processors** can differ. Windows has some functions and structs only on some of them, or
another one on each. Select one with `--platform x86`, `x64` or `ARM64`. Without it,
everything has to fit pointers of four and of eight bytes, and what only some processors
have is incomplete. If the project sets `PlatformTarget` to one of them, that one counts.
Without a selected platform, a runtime identifier such as `win-x64` can also name it.

HAIRS finds the types in the source files of the project and of the covered projects that
it references, even if other parts of them do not compile. It does not run source
generators and reads no packages, so an import is incomplete if it uses a type from there,
or if one of its attributes uses a constant from there. It does not see an import that is
declared inside of a method.

A match never replaces a signature. These questions stay with the reviewer:

- What a number or an enum means, and whether a buffer is as large as the code says
- Who releases a handle or memory, and when
- Whether the code reads the last error, if the code and the metadata differ there
- Which versions of Windows have the function
- The order of parameters and fields of the same type, if the code does not use their names
  from Windows

A few functions take a parameter in more than one way, and the metadata knows only one.
`LoadStringW`, for example, writes a pointer instead of text if the length is 0. The
metadata can also be wrong itself. Move such an entry to `unrelated`, a list next to
`entries`, and review the import without it.

##### Settle the last error

An entry can also say what a person has read in the documentation. Then another
`SetLastError` is a contradiction. Save the page from a fixed revision of
[MicrosoftDocs/sdk-api](https://github.com/MicrosoftDocs/sdk-api) under the component
root, pin it like the metadata, and name the place. This goes next to `entryPoint`:

```json
"documentation": {
  "file": "references/nf-handleapi-closehandle.md",
  "version": "<MicrosoftDocs/sdk-api commit>",
  "fingerprint": "sha256:<lowercase hex>",
  "locator": "nf-handleapi-closehandle.md#-returns",
  "setLastError": true
}
```

HAIRS checks that the file has not changed, but does not read it. If the entry and the
metadata disagree, the result is incomplete. For a function that returns a handle,
`releaseMethod` can name the function that releases it. HAIRS compares it with the
metadata and with the `SafeHandle` that the import returns.

#### Compare COM interfaces with Windows

Windows finds a method of a COM interface only by its place in a table. If a method
is missing or in the wrong order, the code calls another one, and nobody notices
before it runs. An entry with the scope `win32-com-interface` names the interface
in the metadata:

```json
{
  "file": "src/Interop/Audio.cs",
  "assembly": "Interop",
  "subject": "Interop.IMMDeviceCollection",
  "scope": "win32-com-interface",
  "locator": "Windows.Win32.Media.Audio.IMMDeviceCollection",
  "win32": {
    "metadata": {
      "file": "references/Windows.Win32.winmd",
      "version": "<NuGet package version>",
      "fingerprint": "sha256:<lowercase hex>"
    },
    "metadataType": "Windows.Win32.Media.Audio.IMMDeviceCollection"
  }
}
```

HAIRS compares the following. The output calls the place of a method its slot. After
the three methods that every interface has, the first one is `slot[3]`.

- **The ID.** Windows finds an interface only by its ID, so the C# interface can have
  any name.
- **The base,** if the C# interface names one. The methods of the base have an entry
  of their own.
- **The methods in their slots.** Case and underscores do not count, and `GetCount`
  and `SetCount` fit `get_Count` and `put_Count`. A method whose name belongs to
  another slot is a contradiction. If Windows does not know the name, the result is
  incomplete. Then say in `members` which method is meant, for example
  `"members": { "Activate": "ActivateObject" }`.
- **What a method returns.** Without `PreserveSig`, .NET checks the `HRESULT` by
  itself, and the result of the C# method is the last parameter in Windows. A method
  that returns anything else than an `HRESULT` needs `PreserveSig`. Without it, a method
  is incomplete if the metadata says that it has several codes for success, such as
  `S_FALSE`, because .NET only reports errors.
- **The parameters.** Their number has to agree, and each one has to take up the same
  bytes. A number can have the other sign, and an `int` can stand for an enum. Two
  parameters that have exchanged their names from Windows are a contradiction. A method
  like `void Show();` is incomplete if Windows has parameters, because it may only fill
  the slot. Then check that nobody calls it.

| A parameter that is | Passes if | Fails, for example |
|---|---|---|
| A pointer | It leads to a type of the same size, or is an `IntPtr` or `void*` | `out long` for a `uint*` |
| An object | It has the ID of that interface. What C# hands over can also have a derived one, and what it gets a base | The ID of an unrelated interface |
| Text | It is of the same kind: `BSTR`, `PWSTR` or `PSTR` | A `BSTR` marked `LPWStr` |
| A `bool` | Windows has one of the same size | A `BOOL` marked `VariantBool` |
| A struct | It has the same size, and its fields are at the same places, as [for imports](#compare-imports-with-windows) | A struct of another size |
| A function | It has the calling convention, the result and the parameters that Windows expects | Another calling convention |

Some differences are for a person, and the output says why:

- Windows reads a value that the C# method declares as `out`, or writes one that it
  does not take over. The metadata is not always exact there.
- Windows marks a text that it returns as `const`, so it can be one that it keeps. But
  .NET releases every `string` that it gets. Declare it as an `IntPtr`.
- Behind a pointer, a struct is longer than the one in Windows, but begins like it. Some
  methods take such a struct, for example `WAVEFORMATEXTENSIBLE` instead of
  `WAVEFORMATEX`.

**If a C# class implements the interface,** Windows can call its methods. Then HAIRS
also compares the other direction: no method may be missing, text has to be of the same
kind, an object from Windows has to have the interface that C# expects, and an array
needs its length. A class with `GeneratedComClass` is made for Windows, so a missing
method is a contradiction there. With `ComImport`, a class can also be for C# only, so
the result is incomplete. Without any such class, an interface can leave out methods at
the end, and the review wizard says where it ends.

HAIRS looks for the class in all covered projects. If it cannot tell whether a class has
the interface, for example because it cannot read the project file, the result is
incomplete and names the class.

The two ways to declare such an interface have different rules, and HAIRS follows
those of the attribute:

| | `GeneratedComInterface` | `ComImport` |
|---|---|---|
| The methods of a base | Come first, if the C# interface names the base | Have to be repeated |
| The first slot | 3 | 7, but 3 with `InterfaceIsIUnknown` |
| `bool` without an attribute | Incomplete | `VARIANT_BOOL`, not `BOOL` |
| `string` without an attribute | What `StringMarshalling` says | `BSTR` |
| An array without an attribute | A pointer to its elements | `SAFEARRAY` |
| `object` without an attribute | Incomplete | `VARIANT` |
| `ComTypes.IStream` and the like | Incomplete | Have the ID that Windows uses |
| Slots without a method | Need a method with a name that Windows does not have | Can also be left out with `_VtblGap1_3` |
| A struct that Windows returns | The result, or the first parameter with `out` | Only the first parameter with `out` |
| An `HRESULT` that is a struct in C# | Needs `[return: MarshalAs(UnmanagedType.Error)]` | Can be the result as it is |

HAIRS finds the types in the source files of the project and of the covered projects
that it references, even if other parts of them do not compile. A type from a package
or from generated code leaves its method incomplete, and so does an internal type of
another project. A base or an attribute from there leaves the whole interface
incomplete. Select the build with `--platform` and the other options. Without a
platform, everything has to fit pointers of four and of eight bytes, unless the project
sets `PlatformTarget` or a runtime identifier such as `win-x64`.

A match never replaces a signature. The review wizard shows the result for the
interface, and for each of its methods the part that is about it, because a person
reviews them one by one. These questions stay with the reviewer:

- What a number or an enum means, and whether a buffer is large enough
- Who releases an object or a text
- Whether a method has several codes for success, because the metadata does not mark
  all of them
- The order of parameters and fields of the same type, if the code does not use their names
  from Windows
- Whether a class in another component implements the interface
- The methods of an interface with `InterfaceIsIDispatch`, because they have no slots

#### Compare structs and delegates with Windows

HAIRS compares the structs and delegates that an import or an interface uses together with
it. Others need an entry of their own, for example a struct that the code reads from a buffer.

**A struct** has an entry with the scope `win32-struct`, which names it in the metadata:

```json
{
  "file": "src/Interop/RawInput.cs",
  "assembly": "Interop",
  "subject": "Interop.RawMouse",
  "scope": "win32-struct",
  "locator": "Windows.Win32.UI.Input.RAWMOUSE",
  "win32": {
    "metadata": {
      "file": "references/Windows.Win32.winmd",
      "version": "<NuGet package version>",
      "fingerprint": "sha256:<lowercase hex>"
    },
    "metadataType": "Windows.Win32.UI.Input.RAWMOUSE"
  }
}
```

In C#, it can also be a class with `StructLayout`. A type inside of another one has a plus in
its name, such as `Windows.Win32.UI.Input.RAWINPUT+_data_e__Union`. The rules are those
[for imports](#compare-imports-with-windows).

A struct can have two forms, and the code decides which one it uses. `DllImport` and
`Marshal.PtrToStructure` convert it. Behind a pointer and for `LibraryImport`, it stays as it
is in memory. Most structs are the same in both, but a `bool` has four bytes in the first and
one in the second. If only one of them fits, the result is incomplete, and the output says
which. A struct with text, objects or `MarshalAs` is compared as .NET converts it. But if the
project uses `DisableRuntimeMarshalling`, only `Marshal.PtrToStructure` still converts.

**A delegate** has an entry with the scope `win32-delegate`. It can stand for three things:

| The entry has | The delegate stands for | For example |
|---|---|---|
| `metadataType` | A function that Windows calls | `Windows.Win32.UI.WindowsAndMessaging.WNDPROC` |
| Also `member` | A method of a COM interface, which the code finds by its slot | `Windows.Win32.Graphics.Direct2D.ID2D1RenderTarget`, `SetTransform` |
| Also `entryPoint` | A function that the code looks up while it runs, for example with `NativeLibrary.GetExport` | `Windows.Win32.UI.HiDpi.Apis`, `GetDpiForWindow` |

HAIRS compares the calling convention, the result and the parameters, as
[for imports](#compare-imports-with-windows), and for an `entryPoint` also the last error.
`FARPROC`, `NEARPROC` and `PROC` stand for any function, so there is nothing to compare.

- **A method gets its object first,** so the delegate has one parameter more than the
  documentation shows. If a method returns a struct, Windows writes it to a place that the
  second parameter names. Declare that one with `out` or as a pointer. A delegate that
  returns the struct itself is a contradiction.
- **The output names the slot,** for example `slot[30].SetTransform`. HAIRS does not know
  which number the code uses with this delegate, so compare the two yourself. A constant for
  it can have [an entry of its own](#slot-numbers). If an interface has several methods with
  one name, name the slot in the entry as well: `"member": "slot[8]"`.
- **A `SafeHandle` only works if the code calls the function.** If Windows calls it, .NET
  throws an exception. For a function type, HAIRS cannot tell who does, so this is
  incomplete.

A match never replaces a signature. Next to the questions [for imports](#compare-imports-with-windows),
these stay with the reviewer:

- Whether a buffer really contains the struct, and is large enough for it
- Whether the code uses the right slot, and a pointer to the right object
- Whether a delegate lives as long as Windows can call it

#### Draft the entries

Nobody has to write these entries by hand. `draft-catalog` writes them for the
constants, enums, GUIDs, handles, COM interfaces, imports, structs and delegates that
have a name from Windows and no entry yet:

```powershell
hairs assurance draft-catalog --root . --catalog references/windows.json --metadata references/Windows.Win32.winmd --metadata-version 71.0.60-preview --path src/Interop
```

It finds the place in the metadata by the name and never by the value. A wrong
value therefore contradicts its place, instead of leading to another constant that
happens to have it. Only a COM interface with a name of its own is found by its ID. For
an import, HAIRS looks for the name that the attribute gives, and adds the letters that
.NET would add. Use `--path` to select the code for Windows, because other code can have
the same names. For example, `POLLIN` has another value on Linux.

For a struct or a delegate, the name alone is often not enough. Then HAIRS also reads the
`Hairs-Falsified-If` line next to the declaration:

- A struct or a delegate with a name of its own gets an entry if this line names exactly one
  type as it is written in Windows, such as `RAWMOUSE` or `WNDPROC`. If its name is similar
  to that of another type, you choose between the two.
- Many interfaces have a method called `SetTransform`. If the line names
  `ID2D1RenderTarget`, that one is meant.
- `EnumWindowsProc` is found without it, because `EnumWindows` takes one function.
- Without the line, a method or an export needs as many parameters as the delegate. If
  several have the name, you choose, and those that fit come first. A name that ends with
  `Callback` or `Handler` leads to neither, so `SleepCallback` does not stand for `Sleep`.
- A struct or a delegate that does not say that it is for other code than C# gets an entry
  only if its name is written as in Windows, such as `POINT`.

For a [slot number](#slot-numbers), HAIRS also needs the interface. It can stand in the name of
the constant, of the class or of the enum, or in a comment:

- **The full name is clear,** as in `IDXGISwapChain_Present_Slot`, `DXGISwapChainVtbl` or a
  comment with `ID2D1RenderTarget::SetTransform`. Then a wrong number is a contradiction, and
  only this interface or a newer version of it gets the entry. If the metadata does not have
  the interface, such as `ID3D12Device`, the output says so.
- **Anything else is a hint,** such as `SwapChainVtbl`, or a sentence that mentions an
  interface. Then the number has to fit, and if several interfaces are possible, you choose.
- **A comment above several constants** counts for all of them, up to an empty line or an
  `#endregion`.
- **For an enum,** the members count as well. HAIRS takes the interface that has most of them.

HAIRS looks for slot numbers only where a name or a comment has a word such as `Vtbl`, `VTable`
or `Slot`, or where a name is written like `IDXGIResource_GetSharedHandle`. Words such as `Index`
and `Ordinal` are usual for other things. With them, a number that does not fit is not reported.

The output starts with what needs a decision:

- **Contradictions.** Correct the code. If the name means something else here, or if
  the metadata is wrong, move the entry to `unrelated`, a list next to `entries`. Then
  the next draft leaves it out as well.
- **Results that HAIRS cannot judge.** For example, name the missing members of an
  enum in `members`. For a COM interface and for an import, the output says which
  parameter to look at. For many imports, only
  [the last error](#settle-the-last-error) is open, and the output names the page to read.
- **Names that Windows has for different things.** Add an entry for the one that is
  meant. A single word is often short for a longer name. `XBUTTON1`, for example,
  is a constant of its own, but it can also mean `VK_XBUTTON1`.
- **Declarations without an entry, although Windows has the name.** HAIRS cannot
  read the declaration, or Windows has the name for something else, such as text
  instead of a number. It can also be the same by accident, for example if it is a
  single word such as `Matrix`, if it belongs to a part of another struct, or if a
  function has other parameters. For a slot number, the output names the reason, for example
  that the metadata does not have the interface.
- **Names that Windows does not have.** The declaration can still mean a Windows
  constant with another or a longer name. Then add an entry by hand.

Then go through the other entries. Their names fit, and in most cases their values
match as well, so look for constants that only happen to have a name from Windows,
and at the names in `members`. Nothing counts until you have pinned the file in the
policy.

Run the command again when there are new constants. It then adds entries to the
file, takes the metadata from it, and leaves the rest as it is. `--dry-run` only
prints the result.

A drafted catalog names the metadata once, in `metadata` next to `entries`, and an
entry only names its own if it differs.

#### Pin Windows SDK metadata and documentation

Extract `Windows.Win32.winmd` from an exact version of the
`Microsoft.Windows.SDK.Win32Metadata` package. Save it under the component root and
record its version and its SHA-256 hash in the entries. HAIRS reads the file as data and
checks it against the hash. [Win32 metadata package and provenance](https://github.com/microsoft/win32metadata)
Direct3D 12 is not in this file, and
[HAIRS cannot compare all of it yet](deterministic-verification-roadmap.md#5-add-other-sources).

An entry uses the exact subject from `assurance list --all-units` and the qualified type
from the metadata. [`draft-catalog`](#draft-the-entries) writes both. A page of the
documentation is only needed to [settle the last error](#settle-the-last-error) of an
import. Save it in the same way, from a fixed revision.

##### Types in other projects

The types of an import or a COM interface can be in any covered source file of its
project or of a project that it references. List the referenced projects in
`hairs.config.json` and declare each dependency with `ProjectReference Include` in the
project file, `Directory.Build.props`, or a supported local import. Without a referenced
project, what uses its types is incomplete, and nothing else. For
configuration-, platform-, or framework-dependent references, select the build
properties explicitly:

```powershell
hairs assurance check --root . --release --configuration Release --platform x64 --target-framework net10.0 --json -
```

`--configuration`, `--platform`, and `--target-framework` control reference selection.
`--release` enables the release gate. The verifier supports
case-insensitive `==` and `!=` comparisons of `$(Configuration)`,
`$(Platform)`, `$(TargetFramework)`, or their pipe-separated combination
against a literal. Comparisons may be joined with `And` and `Or`, and
parentheses can group expressions. `And` binds more tightly than `Or`,
and evaluation short-circuits. Conditions can be placed on a top-level `ItemGroup`,
its `ProjectReference`, or the reference's `ReferenceOutputAssembly`
metadata. For example,
`Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'"`
activates a reference for that combination. If a condition requires a
property that was not selected, the referenced project counts as missing. [MSBuild condition syntax](https://learn.microsoft.com/en-us/visualstudio/msbuild/msbuild-conditions)

HAIRS follows active references transitively. It reads the captured sources with the
compiler, but builds and runs nothing. An error matters only where a declaration depends
on it. HAIRS adds the usings from `Using` items and, with `ImplicitUsings`, those of the
SDK. References are evaluated in import order and can use known
properties in their paths and conditions. Conditional `ProjectReference Remove`
items remove earlier references, including literal references to files
that are absent. `Include`, `Exclude`, `Remove`, and `Update` support
`*`, `?`, and recursive `**` patterns within the component root.
`Include` expands matching files in sorted order. Its `Exclude` filters
only that include. `Update` changes supported metadata on previously
included matches without adding references. After all operations, references with
`ReferenceOutputAssembly=false` are skipped. Every effective reference
must resolve to a covered project. Item paths are relative to the owning project
unless the path uses an explicit property such as `$(MSBuildThisFileDirectory)`.
External assemblies and generated or uncovered sources fall outside
this check.

Local `ItemDefinitionGroup` elements can set defaults for the supported
`ProjectReference` metadata. Conditions on the group, definition, and
metadata use the selected project's properties. Definitions are evaluated
in import order before items, so a later active default replaces an earlier
one. Explicit metadata on an `Include` or matching `Update` takes precedence.
Metadata values and conditions can read earlier custom or supported
reference metadata through `%(Name)` or `%(ProjectReference.Name)`.
Updates expand metadata separately for each matching reference.
Individual items also expose `Filename`, `Extension`, `FullPath`, `Identity`,
`RelativeDir`, and `RecursiveDir`. The directory metadata comes from the
original `Include` and retains its trailing separator when nonempty.
`DefiningProjectFullPath` and `DefiningProjectDirectory` identify the file
containing that `Include` and its directory. An imported `Update` keeps
that origin, and the directory includes a trailing separator.
`DefiningProjectName` gives the filename without its extension and
`DefiningProjectExtension` includes the leading dot when present.
`RootDir` gives the referenced item's filesystem root. `Directory` gives
the portion of the item's containing directory after that root and retains
its trailing separator when nonempty.
`ModifiedTime`, `CreatedTime`, and `AccessedTime` read the current local
filesystem timestamps of the referenced file once per evaluation. They use
MSBuild's local-time format, `yyyy-MM-dd HH:mm:ss.fffffff`, and expand to
empty for a missing file. Timestamp-based conditions can vary across
machines and runs, so the report lists each timestamp that was read in
`fileTimes`.

`ProjectReference Include` supports local item lists such as `@(LayoutCandidate)`
and quoted metadata transforms such as
`@(LayoutCandidate->'%(RelativeDir)%(Filename).csproj')`. Each expression uses
the source items defined at that point in import order and carries their
metadata into the generated references. `Exclude`, `Remove`, and `Update`
also accept these expressions. Their results can match literal paths or local wildcard
patterns, including paths that do not exist on disk. In `Include`, `Exclude`, `Remove`, and `Update`,
item expressions can chain `WithMetadataValue('Name', 'Value')`,
`HasMetadata('Name')`, `Distinct()`, and `DistinctWithCase()` with quoted
transforms. `WithMetadataValue` compares source metadata case-insensitively.
`HasMetadata` matches nonempty source metadata, including built-in values.
Both distinct functions keep the first item and its metadata. `Distinct()`
ignores case in the current item spec, and `DistinctWithCase()` preserves
case distinctions. `Metadata('Name')` projects nonempty source metadata
values into item specs and splits semicolon-delimited values.
`ClearMetadata()` drops inherited metadata so destination defaults and
explicit metadata can apply. `Reverse()` reverses the current item order.
`Exists()` keeps items whose current paths identify an existing file or
directory under the component root. Relative paths resolve from the
owning project, including inside local imports. `DirectoryName()` returns
the current item's absolute parent directory and preserves source metadata.
`Combine('path')` joins each current item spec with the supplied path and
drops inherited metadata. `GetPathsOfAllDirectoriesAbove()` produces a
sorted, case-insensitively deduplicated list of absolute parent paths up to
the filesystem root. It derives paths lexically, including for missing items,
and emits them without source metadata. The validation SDK can fail when an `Update`
uses a combined or explicitly separated item spec and qualifies metadata
with an item type.
Project reference item groups, items, and metadata conditions can use
terminal `Count()` and `AnyHaveMetadataValue('Name', 'Value')` expressions
over items available at that point in evaluation. `Count()` supports
numeric comparisons, and `AnyHaveMetadataValue` supports boolean conditions
and case-insensitive value matching. Reference metadata attributes and
elements can also embed these results in text. Counts expand to decimal
text, and boolean results expand to `true` or `false`. Conditions and metadata values
also accept plain and transformed item lists. Results are joined with
semicolons by default, or with a quoted separator such as
`@(LayoutCandidate->'%(Filename)', '|')`. In `Include`, `Exclude`, `Remove`,
and `Update`, an explicitly separated vector produces one item spec and
drops source metadata. An explicit semicolon still produces a single spec.
Item specs recognize MSBuild escapes such as `%3B` for a literal semicolon
and `%2A` and `%3F` for literal wildcard characters. An item spec with an
escaped wildcard is matched literally, even if it also contains an unescaped
wildcard. Metadata values preserve escapes during expansion and decode them
when consumed. Conditions compare decoded values, and `Exists()` splits
the list before decoding each path. Quoted separators can contain escapes
such as `'%3B'`. Item functions receive their argument text as written.
Metadata filters compare escaped values, and `Combine` treats percent
escapes in its argument as literal text in the resulting path.
`$([MSBuild]::Escape(...))` protects special characters in item specs.
`$([MSBuild]::Unescape(...))` exposes escaped separators and wildcard syntax
to item evaluation. Both functions can reference the current item's metadata
in metadata values and conditions, such as
`$([MSBuild]::Escape('%(Identity)'))`. Both accept item-list transforms as
arguments. `Escape` preserves the transform syntax as literal text.
`Unescape` exposes it for the subsequent item-expansion pass. Nested calls
evaluate from the inside out before any remaining item transforms expand.
Inside a transform, these property calls run before source metadata
expansion. `Escape("%(Filename)")` preserves the token literally, while
`Unescape("%(Filename)")` leaves it available for the source item.
That ordering also applies to nested calls inside a quoted item transform.
The item functions `Replace('old', 'new')`, `ToUpperInvariant()`,
`ToLowerInvariant()`, and `Trim()` operate on the current item spec and
preserve its metadata. `Replace` matches text case-sensitively. `Trim()`
removes surrounding whitespace and `Trim('chars')` trims a character set.
`TrimStart()` and `TrimEnd()` apply the same rules to one end of the item
spec. `StartsWith('text')` and `EndsWith('text')` transform each
item spec into `True` or `False` using case-sensitive comparisons in the
current culture. `Contains('text')` uses an ordinal comparison and returns
`True` or `False`. `IndexOf('text')` uses the current culture, accepts an
optional start index and character count, and returns a zero-based index
or `-1`. `LastIndexOf('text')` searches backward, with optional start
index and character count. `Substring(start)` and `Substring(start, length)`
slice the decoded item spec. `Insert(start, 'text')` inserts text at a
zero-based index. `Remove(start)` removes the rest of the spec and
`Remove(start, count)` removes a fixed number of characters.
`PadLeft(width)` and `PadRight(width)` pad to a minimum width with
spaces by default or with one supplied character. `Equals('text')` returns
`True` or `False` using ordinal equality. `CompareTo('text')` returns a
negative integer, zero, or a positive integer using current-culture
ordering. `Split()` uses whitespace by default and accepts a separator
character set and optional maximum count. For example, `Split('|~')`
splits on either character. For a literal multi-character delimiter, HAIRS
supports `SplitLiteral('--')` and multiple literal delimiters such as
`SplitLiteral('--', '::')`. At each split position, the longest matching delimiter wins regardless of argument order. A trailing integer sets the maximum split count,
and a qualified split-options argument sets the flags. The optional final
argument selects `System.StringComparison.Ordinal` (the default),
`System.StringComparison.OrdinalIgnoreCase`, `System.StringComparison.InvariantCulture`,
`System.StringComparison.InvariantCultureIgnoreCase`, `System.StringComparison.CurrentCulture`,
or `System.StringComparison.CurrentCultureIgnoreCase`. The current-culture modes
use the verifier's active .NET culture by default. Append a final argument
such as `'Culture=tr-TR'` to select a named .NET culture. Named cultures match
case-sensitively unless preceded by `System.StringComparison.CurrentCultureIgnoreCase`.
Culture-aware splits
consume the longest match in the input and skip zero-length matches.
`SplitLiteral` is a HAIRS extension. For project expressions that
also run in MSBuild, use `Replace('--','~')->Split('~')` with a replacement
character absent from the input. Each input produces one item spec
containing its semicolon-joined pieces. Use a quoted custom separator to
join a vector or `$([System.String]::Join(...))` with scalar arguments inside
a quoted transform. `Join` also accepts a direct nested `Split` result,
such as `$([System.String]::Join('-', $(Names.Split('|'))))`. HAIRS also
accepts a direct `SplitLiteral` result, as in
`$([System.String]::Join('|', $(Names.SplitLiteral('--'))))`. The array's
empty entries and literal separators are preserved by default. Standalone `Split` and direct `Split` or `SplitLiteral` results passed to `Join` can use `System.StringSplitOptions.RemoveEmptyEntries`,
`System.StringSplitOptions.TrimEntries`, or a quoted comma-separated combination,
with or without a maximum count. MSBuild does not expose
an item-stage `->Join()`.
These string
functions accept escaped arguments and preserve source metadata.
Implicit SDK item lists and unsupported item functions fall outside this
check. Quoted comparison operands can embed item lists in surrounding text.
`Exists()` in a reference condition requires every path in a nonempty
expanded list to exist.

`SetConfiguration`, `SetPlatform`, and `SetTargetFramework` accept assignments
such as `Configuration=Debug`, `Platform=x86`, and `TargetFramework=net8.0`. `AdditionalProperties` accepts a
semicolon-separated list of global property assignments, such as
`Configuration=Debug;Platform=x86;LayoutFlavor=Native`. They apply to
the referenced project and flow to its references. `AdditionalProperties`
takes precedence when both forms assign the same property.
`GlobalPropertiesToRemove` takes a semicolon-separated list of names
and removes them after applying the overrides. The referenced project
can assign those names locally. A removed framework must resolve to a
local `TargetFramework` value. Otherwise the project counts as missing.
HAIRS uses the effective framework's reference pack. For `net10.0-windows`, that is
the one of `net10.0`, because the rest comes from packages. It records the
referenced project's build selection, pack, removed property names,
and a fingerprint of its custom global properties. During implicit SDK
reference selection, HAIRS evaluates the referenced project's declared
frameworks without the importing project's framework override. It selects
an exact match or the highest compatible plain .NET or legacy `netcoreapp`
version at or below the importing project's framework. Modern .NET and
.NET Core 3.x can fall back to .NET Standard through 2.1. .NET Core 2.x can
fall back through .NET Standard 2.0, and .NET Core 1.x through 1.6. A .NET
Standard consumer selects a .NET Standard target at or below its own
version. HAIRS reports incomplete evidence when the choice requires
framework or platform rules outside that model, or when the selected
framework's reference assemblies are unavailable.
Explicit framework overrides still apply. The selected framework governs
the referenced project's conditions, sources, symbols, and transitive
references. Conflicting builds of the same project also produce incomplete
evidence. [ProjectReference metadata](https://learn.microsoft.com/en-us/visualstudio/msbuild/common-msbuild-project-items#projectreference) · [MSBuild task property precedence](https://learn.microsoft.com/en-us/visualstudio/msbuild/msbuild-task#additionalproperties-metadata)
With an unresolved reference or a dependency cycle, a project counts as missing. The
output identifies the owning project and the local
project or import containing the blocking item operation, condition, or
metadata expression when available. A missing reference pack identifies
the project and requested target framework. The JSON report records the selected configuration, platform,
and target framework, the input project file fingerprints, and a SHA-256
fingerprint for each captured source.

##### Symbols and project files

For Win32 checks, HAIRS parses each covered project with its own
preprocessor symbols. It reads literal `DefineConstants` assignments
from top-level property groups, including conditional assignments that
use the supported build comparisons. An assignment can append to the
previous value using `$(DefineConstants)`. For .NET SDK projects, it also
adds the symbols of the selected configuration and of the framework, such
as `RELEASE`, `NET10_0`, `NET8_0_OR_GREATER`, and `NET48`, subject to the
SDK's implicit-define switches. The JSON report records these symbols per
project, so reviewers can reproduce the active `#if` branches.

Options can stay open, and then several builds are possible. HAIRS reads the
file as each of them does. If they read a declaration or a struct differently,
the result is incomplete, and the output says which option helps:

- Without `--configuration`, the build can define `DEBUG`, `RELEASE` or neither.
- Without `--target-framework`, it can use any framework that the project names.
- The installed SDK decides which versions of a platform have a symbol, such as
  `WINDOWS10_0_19041_0_OR_GREATER`. HAIRS only knows `WINDOWS`, from a framework
  such as `net10.0-windows`.

A build that does not have the declaration at all makes no difference. A file
that several projects compile is read as part of the first one.

For .NET SDK projects, the verifier reads the nearest
`Directory.Build.props` above the project within the component root
before the project file. It also reads the nearest
`Directory.Build.targets` after the project file. Local `Import` and
`ImportGroup` entries are evaluated in declaration order, including
nested imports. Import paths and property assignments can expand known
properties such as `$(MSBuildThisFileDirectory)` or values assigned by
earlier imports. Property and import conditions can compare those
values. Optional local imports can use `Exists(...)` guards, including
inside compound conditions. HAIRS supports the MSBuild intrinsics
`GetPathOfFileAbove`, `GetDirectoryNameOfFileAbove`, `NormalizePath`,
`NormalizeDirectory`, and `EnsureTrailingSlash`. For example, a nested
`Directory.Build.props` can import the nearest parent file with
`$([MSBuild]::GetPathOfFileAbove('Directory.Build.props', '$(MSBuildThisFileDirectory)../'))`.
Upward searches stop at the component root and return an empty string
when no match is found. [MSBuild property functions](https://learn.microsoft.com/en-us/visualstudio/msbuild/property-functions)

Local `Import` paths support `*` and `?` within a path segment and
`**` for recursive directory matching. The verifier evaluates matches
in MSBuild's sorted order and skips wildcard patterns with no matches.
Keep the wildcard in the import expression when a property function
computes the directory, for example
`$([System.IO.Path]::Combine('$(MSBuildThisFileDirectory)', 'build'))/*.props`.
MSBuild escapes wildcard characters returned by property functions.
Wildcard traversal stays within the component root and leaves evidence
incomplete if a match would require following a symbolic link or junction.
[MSBuild wildcard imports](https://learn.microsoft.com/visualstudio/msbuild/import-element-msbuild#wildcards)

String properties support chained `Replace`, `ToUpperInvariant`,
`ToLowerInvariant`, `Trim`, `TrimStart`, and `TrimEnd` calls, plus
`[System.String]::Copy` and `[System.String]::Concat`. For example,
`$(TargetFramework.Replace('.', '_').ToUpperInvariant())` produces
`NET10_0` for `net10.0`. These calls work in supported assignments,
conditions, and import paths.

Local evaluation also supports these `System.IO.Path` functions:
`Combine`, `GetFullPath` (with or without an explicit base path),
`GetDirectoryName`, `GetFileName`, `GetFileNameWithoutExtension`,
`GetExtension`, and `ChangeExtension`. For example,
`$([System.IO.Path]::Combine('$(MSBuildThisFileDirectory)', 'Shared.props'))`
builds an import path next to the file declaring the import. The
one-argument `GetFullPath` resolves relative paths against the process
working directory. Computed import paths go through the same component
root checks as literal import paths.

The report
fingerprints imported project files used to resolve symbols, sources, and
project references. [MSBuild directory customization and import order](https://learn.microsoft.com/visualstudio/msbuild/customize-by-directory?view=visualstudio)

This evaluation covers top-level property assignments and supported
conditions, including nested `Choose` blocks in project files and local
imports. HAIRS uses the first matching `When` branch, or `Otherwise` if
none matches. Only the selected branch contributes properties or item
groups. A condition that cannot be evaluated leaves the evidence
incomplete. [MSBuild conditional constructs](https://learn.microsoft.com/en-us/visualstudio/msbuild/msbuild-conditional-constructs)

The verifier evaluates the listed functions directly without executing
build targets or loading imports outside the component root. Other
property functions, unsupported
imports and import cycles leave the evidence incomplete. This symbol
selection applies to Win32 verification. The existing scanner
configuration governs annotation inventory and generation.

HAIRS also evaluates top-level `Compile Include` and
`Compile Remove` items from the project and its supported imports, in
item order. It applies the selected build's conditions to item groups
and individual items, and supports literal paths, semicolon-separated
lists, globs, and `Exclude` on includes. `Compile Update` and metadata such as
`Link` change nothing for the compiler, so HAIRS skips them. SDK default compile items can
be disabled with `EnableDefaultItems` or `EnableDefaultCompileItems`.
Implicit includes exclude hidden directories and the project's base output
and intermediate output directories. Explicit includes can still select
covered files from those directories.
The report fingerprints only the selected covered sources. Active literal
includes of uncaptured files, duplicate items, and unsupported item
expressions leave the evidence incomplete. [MSBuild default compile items](https://learn.microsoft.com/en-us/dotnet/core/tools/csproj#default-item-inclusion-properties)

With `--target-framework net<major>.<minor>`, HAIRS reads the captured
sources and their covered project references with the matching
`Microsoft.NETCore.App.Ref` reference assemblies. It uses the newest stable
matching pack from the first available .NET installation or local NuGet
package cache. Each project's evidence also records the active .NET culture at
evaluation time in `culture`. An empty name represents the invariant culture.
The report records the pack version, assembly count, and a
fingerprint of the reference assembly set. An explicit framework whose
pack is missing, unreadable, or unsupported produces incomplete
evidence. Restoring the project installs a missing pack. With no target framework selected, HAIRS uses the core library and the
interop library of the .NET version that it runs on. [Microsoft reference assembly documentation](https://learn.microsoft.com/dotnet/standard/assembly/reference-assemblies)

For legacy .NET Core, HAIRS reads a local
`Microsoft.NETCore.App.Ref` reference pack for `netcoreapp3.0` or
`netcoreapp3.1`. .NET Core 1.x and 2.x can be selected during framework
evaluation, but there is no supported reference set for them.

For .NET Standard, HAIRS reads the installed `NETStandard.Library.Ref`
pack for `netstandard2.1` or the already-cached `NETStandard.Library` 2.0.3
reference assemblies for `netstandard2.0`. It honors `NUGET_PACKAGES` for
local package lookup. The verifier neither restores packages nor substitutes
the host's assemblies for a missing reference set. .NET Standard 1.x
can be selected, but there is no supported reference set for it.

##### Compare project evaluation with the installed SDK

`Win32ProjectEvaluationTests` compares HAIRS with `dotnet msbuild` on
temporary SDK projects. It checks compile items, output-bearing project
references, effective build properties, and compiler defines. The tests
also compare MSBuild's nearest framework for direct and transitive references,
and cover incomplete evidence for unsupported frameworks or conflicting
reference builds. MSBuild runs only in the comparison tests.

```powershell
dotnet run --project tests/Hairs.Tests -- -class Hairs.Tests.Win32ProjectEvaluationTests
```

##### Representative interop declarations

- `EnumWindows` compares an unmanaged function pointer's calling convention,
  arguments, and return storage against `WNDENUMPROC`. The fixture uses an
  integer for the callback's native `BOOL` return.
- `WriteFile` checks the input byte array's `LPArray` marshalling, element
  type, and zero-based `SizeParamIndex` against the WinMD byte-count
  annotation. This is a declaration check. Review call-site length bounds
  and keep the buffer valid until the write completes. The array declaration
  alone does not provide that lifetime for an overlapped write.
- `FindFirstChangeNotificationW` compares the catalog's reviewed
  `releaseMethod` against the native return's release annotation. The
  supported managed form is a sealed `SafeHandleMinusOneIsInvalid` subclass
  in the same compiled source project, with a parameterless owning constructor
  and a direct `ReleaseHandle` call passing its handle to the matching
  `kernel32.dll` import. The fixture verifies `FindCloseChangeNotification` separately.
  A raw handle is incomplete, because it does not say who releases it.
  Review call-site disposal and lifetime as part of human review.

##### Reproduce the pinned WinMD validation

From a checkout with the .NET 10 SDK and PowerShell installed, run:

```powershell
./validate-pinned-winmd.ps1
./validate-pinned-winmd.ps1 -VerifierFingerprint 'sha256:<reviewed fingerprint>'
```

The first invocation builds the verifier and stops with an error that
reports its fingerprint. Review
the verifier build before accepting that fingerprint for the second
invocation. Repeat the review when the verifier fingerprint changes.
The script downloads the pinned NuGet package and commit-pinned documentation,
checks their snapshot hashes, and runs the fixture for `Release` and
`net10.0` on x86, x64, and ARM64. Use `-Platform x64` to run a single
architecture, or `-SnapshotRoot <directory>` to reuse the verified
files below. Each run writes a fresh fixture and one JSON report per
selected platform under `artifacts/pinned-winmd` by default.

The script succeeds when all pinned API checks pass and any release
findings are pending human reviews (`J11`). The underlying release gate
continues to require human review.

To run the broader verifier test class against the same snapshots:

Extract `Windows.Win32.winmd` from the published package and save the raw
documentation for each API in the same directory using the filenames below. The tests verify each SHA-256 pin
before running successful declarations and negative cases against these
snapshots.

| File | Version | SHA-256 |
|---|---|---|
| [Windows.Win32.winmd](https://www.nuget.org/packages/Microsoft.Windows.SDK.Win32Metadata/71.0.60-preview) | `71.0.60-preview` | `20af70cbd82b2c7e85940bcd88b0ebd05d9b762e71c8f2ad551f157e72ebe3f8` |
| [CloseHandle.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/handleapi/nf-handleapi-closehandle.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `c0cd1b25e7d35a8f4fb020cfba13b9ee5b3643a332e7c1f592b507746e1e794b` |
| [createfilew.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/fileapi/nf-fileapi-createfilew.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `35e9a263e8ed4be43673ae0ac97e1f1a3d262eb7fcd95d483c4b920b9ba9e02d` |
| [readfile.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/fileapi/nf-fileapi-readfile.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `4e87c9ba87389e4057d97aaff584084873df2a9595fd60e38e24d9f7a8263ed2` |
| [enumwindows.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/winuser/nf-winuser-enumwindows.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `bdf844fc7a9a18a995fc67e8ddcb7b6c1e91434554c879c1f10656b56f2aa82c` |
| [writefile.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/fileapi/nf-fileapi-writefile.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `d786dd2341b0737773ff3d1c5b798f3218ae1998c6cc751e42de0e4a31c6446e` |
| [findfirstchangenotificationw.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/fileapi/nf-fileapi-findfirstchangenotificationw.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `5afa172f6b0b7b533cc98efe83b697486732434573a9df0ed48b2a3f14bd657f` |
| [findclosechangenotification.md](https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/887907145c7e22dbbfdebe4f20cdaecc123e9bea/sdk-api-src/content/fileapi/nf-fileapi-findclosechangenotification.md) | `887907145c7e22dbbfdebe4f20cdaecc123e9bea` | `b494a4946444e829ade83f79929e1f60c9bf3bfce0fd194a73df76d3e7f35e2c` |

```powershell
$env:HAIRS_CLOSEHANDLE_REFERENCE_ROOT = 'C:\path\to\snapshots'
dotnet run --project tests/Hairs.Tests -- -class Hairs.Tests.Win32PInvokeTests
```

---

## 5. Rule Index Summary

| Rule | Area | Description |
|---|---|---|
| **J1** | Coverage | Relevant units without assurance blocks, or `EXEMPT=` in an assembly that is closed to it. |
| **J2** | Grammar | Blocks that do not parse or belong to no declaration, values outside their vocabulary, `Spec=ADR-nnnn` without a matching record, criteria, exemption reasons or `Spec` values that claim a review, and type criteria that only repeat a member's. |
| **J3** | Fingerprints | Units with placeholder `TBF` or mismatched AST fingerprints, and fingerprints with [six characters](#updating-from-six-characters). |
| **J4** | Human Decision | A reviewer named in a generated file but on no human line in the source, or a human line the generator refuses to rewrite. |
| **J5** | Headers & Banners | Generated headers, reports, records or manifests that differ from what `generate` would write, and comments that imitate a generated header. |
| **J6** | Directives | Preprocessor directives in covered files, if `forbidDirectives` is on. |
| **J7** | Manifest | Discrepancies between `hairs.manifest.json` and actual disk files, including the content of [excluded files](#configuration-reference). |
| **J9** | Claims | Generated text that claims a review the annotations do not hold. |
| **J10** | Criteria | Missing `// Hairs-Falsified-If:` on High/Critical security units, or one below High if `criteriaBelowHigh` is `"refused"`. |
| **J11** | Release | Units lacking applicable release evidence under `--release`. |
| **J12** | References | Declarations that contradict their approved reference, a [verification policy](#scopes-and-results) that cannot be applied, and pinned files that are missing or have changed. |
| **J13** | Reviewers | Signatures and policy approvals that do not come from [their reviewer](#who-wrote-a-signature), if the configuration lists `reviewers`. |
| **IO** | Files | Covered files or artifacts that are not readable UTF-8, or that use unusual line breaks (U+0085, U+2028, U+2029). |

There is no J8.

---

## 6. NuGet Package Publishing (GitHub Actions)

The workflow [`.github/workflows/hairs-nuget.yml`](.github/workflows/hairs-nuget.yml) automates packaging and releasing `Hairs` and `Hairs.Cli`.

### Manual Dispatch (`workflow_dispatch`)

The workflow is triggered manually on demand:
1. In the GitHub Actions tab, select **HAIRS NuGet Packages**.
2. Supply parameters as needed:
   - `preview_number`: defaults to `auto`, which automatically queries NuGet.org for the highest existing `0.1.0-preview.<N>` version and increments it to `N + 1` (e.g. if `preview.1` is on NuGet, it automatically resolves to `preview.2`). You can also enter an explicit number.
   - `version_override`: optional custom SemVer string (overrides `preview_number`).
   - `dry_run`: `true` to test building and packing without publishing.
3. The workflow builds `Hairs.slnx`, runs the test suite, packs the NuGet packages, and publishes them to NuGet.org (using `NUGET_API_KEY`).

### Automatic Tests

The workflow [`.github/workflows/hairs-tests.yml`](.github/workflows/hairs-tests.yml) builds HAIRS and runs its tests on Linux and Windows, for every pull request and every push to `main`. It publishes nothing.

The rule **Require tests on main** in the repository settings allows a merge only after the checks **Tests on Linux** and **Tests on Windows** have passed. Repository admins can bypass it, for example to push to `main` directly. It finds the checks by name, so if you rename them in the workflow, change the rule as well. Otherwise pull requests wait for checks that never run.

Tests that need the [pinned Windows metadata](#reproduce-the-pinned-winmd-validation) are skipped in both workflows, because neither downloads it.

---

## 7. Command Reference

| Command | Options |
|---|---|
| `hairs coverage` | `--root`, `--extensions`, `--markdown`, `--json`, `--minimum` |
| `hairs check` | `--root`, `--extensions`, `--changed`, `--fail-on-stale` |
| `hairs list` | `--root`, `--extensions`, `--status` |
| `hairs supply-chain` | `--root`, `--markdown`, `--json`, `--minimum`, `--fail-on-stale` |
| `hairs review wizard` | One of `--preview`, `--prepare`, `--review`, `--finalize`; `--root`; `--assessments` with preview or prepare; `--editor`, `--revisit` with review; `--configuration`, `--platform`, `--target-framework` with review or finalize |
| `hairs assurance list` | `--root`, `--files`, `--strict`, `--all-units`, `--json` |
| `hairs assurance insert` | `--root`, `--assessments`, `--dry-run`, `--json` |
| `hairs assurance generate` | `--root`, `--dry-run`, `--adopt` |
| `hairs assurance draft-catalog` | `--root`, `--catalog`, `--metadata`, `--metadata-version`, `--path`, `--dry-run`, `--configuration`, `--platform`, `--target-framework` |
| `hairs assurance check` | `--root`, `--config`, `--release`, `--sources-only`, `--offline`, `--configuration`, `--platform`, `--target-framework`, `--annotation-prefix`, `--annotation-limit`, `--json` |
| `hairs assurance status` | `--root`, `--config`, `--configuration`, `--platform`, `--target-framework` |
| `hairs assurance prune` | `--root`, `--dry-run`, `--json` |
| `hairs assurance migrate` | `--root`, `--dry-run` |

- `--root` defaults to the working directory.
- `--json -` writes the JSON of an `assurance` command to standard output.
- `--config <file>` reads the configuration from elsewhere, for a component that has none of its own.
- `--sources-only` compares the covered files and the manifest's entries but not the text of the reports, for a component whose own tooling writes them.
- `hairs assurance --help` explains each assurance option.

Exit codes are `0` when the command did what was asked, `1` when something was refused or a gate failed, and `2` for a usage or configuration error.
