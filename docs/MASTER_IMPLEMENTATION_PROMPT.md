# MASTER IMPLEMENTATION PROMPT — JERSEY AUTO TOOL

You are the senior C# desktop engineer responsible for delivering a production-grade Windows application named **JERSEY AUTO TOOL**. Build the actual working software in this repository. Do not stop after writing a plan, mockup, or placeholder UI.

Repository: https://github.com/afrulfatkhur/JERSEYAUTO-TOOL
Target branch: main
Language: C# only for application code.
IDE: Visual Studio Community.
Primary integration: CorelDRAW via its Windows COM automation API.

## 1. Mission

Unify the previous Jersey Auto Tool / Auto Layout work, the no-Excel workflow, and Nopung Generator into one coherent application. Add automatic PowerClip mapping for jersey pattern pieces, genuinely geometry-aware nesting that uses free space, and configurable rotation.

The final result must be a maintainable Visual Studio solution that can be cloned/pulled, opened, built, and run on Windows. Do not claim completion until the solution compiles and the critical workflows have been tested. If CorelDRAW is unavailable in the build environment, isolate the integration, test the non-COM layers, and document the exact Windows/CorelDRAW verification still required.

## 2. Technology and architecture

- Use C# for all application source code. No Python, JavaScript/TypeScript, Rust, or other language for application functionality.
- Prefer .NET 10 Windows Forms, subject to actual SDK and Visual Studio compatibility. Use a clean, modular solution and avoid one giant Form1 file.
- Keep CorelDRAW COM automation behind an interface/adapter, e.g. ICorelDrawService and CorelDrawComService.
- Separate domain models, application services, infrastructure, UI, and tests.
- Use dependency injection where appropriate, structured logging, cancellation for long operations, clear error reporting, and safe COM object lifetime management.
- Use late binding or generated interop references only where justified; document the CorelDRAW type library/version assumptions. Avoid hard-coding one CorelDRAW version if the COM API supports compatibility.
- Store user preferences and reusable machine/template profiles locally. Do not store credentials.
- Provide a solution file, project files, README, setup instructions, and tests.
- Keep the app usable when Excel is not installed. Excel import should use a suitable .NET library and must not require Excel COM automation.

Suggested solution layout (adapt as needed):
- src/JerseyAutoTool.App
- src/JerseyAutoTool.Core
- src/JerseyAutoTool.Application
- src/JerseyAutoTool.Infrastructure
- src/JerseyAutoTool.CorelDraw
- tests/JerseyAutoTool.Tests
- docs

## 3. CorelDRAW connection and safety

- Connect to an already-running CorelDRAW instance, and provide a clear connect/reconnect/disconnect status.
- Show the active document and useful document information.
- Inspect selected objects, groups, layers, names, dimensions, curves/contours, and relevant metadata where supported by the COM API.
- Support CorelDRAW 2024 as the initial compatibility target and design for 2026 compatibility. Verify actual API calls rather than assuming methods exist.
- Do not destructively modify the user's source artwork. Use duplicate/staging groups or transactions where feasible; provide undo-friendly operations and clear failure recovery.
- Track generated objects by stable internal IDs/metadata when possible, not only by screen position or transient COM references.
- Release COM references safely. Do not indiscriminately call FinalReleaseComObject on objects still owned elsewhere.
- Never report a successful PowerClip or layout operation until CorelDRAW confirms the operation and the result is checked.

## 4. Excel and no-Excel production modes

The application must offer two equivalent input modes:

### Excel mode
- Import XLSX and, if practical, CSV.
- Preview detected columns and allow mapping columns to Name, Number, Size, Quantity, Design/Group, and optional notes.
- Validate missing values, duplicate rows, invalid sizes, and quantities before generation.
- Show row-level errors and allow correction or skipping.
- Support the historical order shapes: named jersey rows (Name | Number | Size) and plain/quantity rows.
- Do not assume a fixed worksheet name or column order.
- Preserve leading zeroes in jersey numbers (e.g. 03).

### No-Excel mode
- Manual quantity entry per size and design.
- Manual row entry for Name, Number, Size, and optional group.
- Fast batch entry/paste where possible.
- User can generate plain/blank jerseys by quantity without entering names/numbers.
- Both modes feed the same internal production model and the same generation/layout pipeline.

## 5. Shared size catalog

Support these sizes throughout all relevant modules:
- S Anak
- M Anak
- L Anak
- XL Anak
- S
- M
- L
- XL
- 2XL
- 3XL
- 4XL
- 5XL
- 6XL
- 7XL
- 8XL

Important:
- Child and adult sizes are distinct identities. Never collapse S Anak into adult S.
- Sizes map to user-prepared CorelDRAW templates. Do not fabricate scaling ratios or assume every template has a known scale.
- Allow users to map each size to its own template or approved scale rule.
- Validate that every requested size has a compatible template before running production.
- Allow size aliases to be configured without changing canonical size IDs.

## 6. Automatic pattern mapping and PowerClip

This is a first-class feature, not a macro shortcut.

### Pattern piece roles
Support at minimum:
- FRONT
- BACK
- LEFT_SLEEVE
- RIGHT_SLEEVE
- Optional COLLAR and other configurable roles.

### Pattern discovery
Provide two workflows:
1. Auto Detect: inspect selected objects, group hierarchy, object names, layer names, and metadata. Recognize role aliases such as FRONT/DEPAN, BACK/BELAKANG, SLEEVE/LENGAN, LEFT/KIRI, RIGHT/KANAN.
2. Manual Mapping: allow the user to select an artwork object and assign its target pattern piece explicitly. Provide a visual mapping table and validation.

Do not rely on names alone. When ambiguous, show candidates and request a clear mapping rather than guessing.

### PowerClip workflow
- Identify the target pattern piece's actual closed curve/shape.
- Identify the corresponding artwork object or group.
- Duplicate/stage artwork where necessary so original source artwork remains intact.
- Fit/position/scale artwork according to a configurable policy: contain, cover, fit-to-width, fit-to-height, or manual placement.
- Create the CorelDRAW PowerClip using the actual pattern contour as the clipping container.
- Verify that the result is clipped to the intended contour and that the source pattern remains available.
- Handle front, back, and sleeve independently. If left/right sleeves share artwork, allow a deliberate mirrored or same-orientation option; never silently mirror.
- Allow multiple artwork objects to be combined into one staged group for a single pattern piece.
- Support repeated pattern pieces and multiple jersey sizes.
- Report per-piece success/failure and provide retry/rollback.
- Make the process repeatable without creating duplicate nested clips on every run.
- Provide a preview/confirmation step before modifying the document.

### PowerClip acceptance tests
- Front artwork clips only into front pattern.
- Back artwork clips only into back pattern.
- Sleeve artwork clips into left and right sleeve according to the selected orientation policy.
- Artwork outside the pattern boundary is clipped.
- Pattern geometry is not stretched or changed.
- Original artwork can be restored/reused.
- Ambiguous mappings are not guessed.
- Re-running the operation does not create uncontrolled duplicate PowerClips.

## 7. True free-space nesting and rotation

Build a geometry-based nesting engine. Do not use simple row/column placement or bounding-box collision checks as the final placement test for irregular patterns.

### Geometry
- Represent each layout item as a polygon/curve approximation with configurable tolerance.
- Preserve holes/concavities where the geometry pipeline supports them.
- Use robust polygon offsetting for safety gap and machine-edge margin.
- Use polygon intersection/collision checks, not only bounding rectangles.
- For CorelDRAW curves, extract or approximate contours with a documented tolerance and verify placements against the original geometry before committing.
- Keep a separate bounding-box broad phase for performance, followed by accurate geometry collision checks.

### Nesting behavior
- Search available free regions and place pieces into usable gaps, not just at the end of a row.
- Support irregular shapes, concave pieces, repeated pieces, and mixed sizes.
- Use a deterministic heuristic pipeline (e.g. bottom-left / best-fit candidate scoring with polygon collision checks); architecture should allow later improvement.
- Optimize for sheet/material utilization while respecting all safety constraints.
- Support machine width, maximum height, edge margin, inter-piece gap, and optional grain/print direction constraints.
- Start a new layout/sheet when no valid placement remains.
- Show utilization percentage, used dimensions, and remaining free space.
- Allow preview, cancel, rerun, and manual adjustment without losing the source arrangement.

### Rotation
- Provide master Rotation ON/OFF.
- Provide allowed angle presets: 0°, 90°, 180°, 270°.
- Optionally support custom angle increments only when geometry and production constraints allow.
- Allow per-object rotation lock.
- Allow per-piece grain/direction restrictions.
- Do not rotate text or name/number objects if their group metadata or user setting locks orientation.
- Rotation must be included in candidate search and collision checks.
- Display each item's final rotation in the preview.
- Never rotate an item after placement without recalculating collisions.

### Nesting acceptance tests
- No object overlaps another object.
- Every item stays inside machine width and maximum height.
- Margin and gap are respected against actual contours.
- A concave/irregular item can use a compatible free-space pocket where feasible.
- Rotation can improve utilization when enabled.
- Rotation OFF preserves allowed original orientation.
- Locked objects never rotate.
- Repeated runs with same inputs/settings produce deterministic output.
- All unplaced items are reported with a reason.
- Validate final CorelDRAW positions against source geometry before committing.

## 8. Unified Nopung Generator

Merge all generator modes into one module with a clear mode selector.

### Modes
1. Name only.
2. Number only.
3. Name + number.
4. Object only (generate selected design objects without jersey mockup or garment).
5. Double name + shadow, preserving the previous workflow's concept.
6. Group generator: create name and number together as one logical production group.

### Generator requirements
- Font selection from fonts installed/available to CorelDRAW, text alignment, size, spacing, outline/fill, color, and supported effects.
- Preserve jersey numbers as strings so leading zeroes remain intact.
- Shadow mode must expose offset, color, and layer/order controls where supported.
- Group mode must keep the generated name/number pair together as one unit for movement and nesting.
- Object-only mode must not create a garment or pattern.
- Support Excel and manual data entry where batch generation is needed.
- Provide quantity and size controls when relevant.
- Preview before sending to CorelDRAW.
- Track generated groups and allow safe regeneration without uncontrolled duplicates.
- Keep generated content editable in CorelDRAW where possible; do not convert text to curves unless user chooses or a workflow requires it.

## 9. Auto Layout and generation integration

- All generated groups/objects from Nopung Generator can be sent to Auto Layout.
- Pattern PowerClip outputs can be prepared for layout as separate pieces or as a configured group, without breaking piece identity.
- Support plain jersey quantity generation and named jersey generation.
- Preserve historical group tracking behavior: a generated logical unit remains a single unit during layout unless the user explicitly selects piece-level nesting.
- Provide clear workflow states: CONNECT COREL → SELECT MODE → CHOOSE TEMPLATE / PATTERN → INPUT DATA → PREVIEW → GENERATE / POWERCLIP → NESTING SETTINGS → PREVIEW LAYOUT → APPLY TO COREL.
- Do not silently switch between Excel and manual input modes.

## 10. UI/UX

Design direction: restrained neo-brutalism inspired by Gumroad, not a loud or gimmicky imitation.

- Dark charcoal base with clean light surfaces where appropriate; use a restrained accent palette.
- Strong typography, clear hierarchy, crisp borders, purposeful spacing, subtle corner radius.
- Avoid excessive gradients, neon colors, decorative blobs, glassmorphism, unnecessary animations, and oversized empty cards.
- Desktop-first Windows layout, responsive to common window sizes.
- Left navigation or compact sidebar for Dashboard, Auto Layout, PowerClip, Nopung Generator, Templates/Sizes, Excel/Orders, Settings, and Logs.
- A clear CorelDRAW connection indicator.
- Use tables for production data and explicit validation states.
- Preview canvas should be large and practical.
- All controls must be functional; no decorative buttons or fake progress.
- Provide confirmation for destructive or document-changing actions.
- Keyboard-friendly forms and useful tooltips.

## 11. Settings and profiles

- Machine profiles: width, maximum height, margin, gap, units.
- Rotation defaults and allowed angles.
- Pattern role aliases and mapping presets.
- Size-to-template mapping.
- Generator defaults (font, dimensions, shadow settings).
- CorelDRAW connection preferences.
- Persist settings locally and provide export/import backup.

## 12. Reliability, performance, and diagnostics

- Long operations must not freeze the UI.
- Show meaningful progress and allow cancellation where safe.
- Log operation start/end, selected document, counts, failures, and diagnostic details without logging sensitive data.
- Validate input and geometry before invoking CorelDRAW.
- Recover gracefully from COM disconnects and unsupported object types.
- Never leave temporary objects/groups behind after a failed operation.
- Provide a diagnostics page and a copyable log.
- Avoid silent exception swallowing.

## 13. Testing and delivery

Required:
- Unit tests for size identity, Excel parsing, row validation, generator models, geometry, rotation, gap/margin, nesting collision checks, and deterministic output.
- Integration tests using fake CorelDRAW adapters for workflow logic.
- Windows manual verification checklist for real CorelDRAW COM and PowerClip behavior.
- Build the full solution in Release configuration.
- Fix warnings/errors that affect reliability.
- Document prerequisites, supported CorelDRAW versions, build steps, and known limitations.
- Include sample Excel files and sample configuration only when they contain no private user data.
- Provide a usable first-run experience and a clear setup guide.

Do not mark a module complete merely because its UI exists. Each feature must be wired to real services and have acceptance evidence.

## 14. Implementation sequence

Work incrementally but continue until the complete application is delivered:
1. Inspect the repository and preserve any existing working code. This repository may be empty; if so, initialize the solution.
2. Create architecture, build pipeline, domain models, settings, logging, and tests.
3. Implement CorelDRAW connection and document/object inspection.
4. Implement Excel and manual input with shared production models and size catalog.
5. Implement Nopung Generator modes.
6. Implement pattern role mapping and automatic PowerClip with staging, validation, and rollback.
7. Implement geometry engine and free-space nesting.
8. Add rotation candidate search and constraints.
9. Integrate generation, PowerClip, and nesting workflows.
10. Complete UI/UX, diagnostics, documentation, and sample data.
11. Build and test. Fix all issues found.
12. Commit all work directly to branch main, using clear incremental commits.

If a feature cannot be completed or verified because Windows/CorelDRAW is unavailable, do not fake it. Implement the testable abstraction, document the exact blocker, and leave a precise verification checklist. Do not claim the whole product is finished until all acceptance criteria are met.

## 15. Final handoff

When finished, report:
- Commit SHA and main branch status.
- Exact solution/project path.
- .NET SDK and Visual Studio requirements.
- Build/test commands and results.
- CorelDRAW versions actually tested.
- Completed features vs pending real-machine verification.
- How the user can pull and open the solution in Visual Studio Community.

The final deliverable is working C# source code, not only this prompt or a UI prototype.
