# JERSEY AUTO TOOL

Unified Windows desktop application for jersey production workflows, built in C# and integrated with CorelDRAW.

## Product scope

- CorelDRAW connection and document/object inspection.
- Excel import and no-Excel manual quantity workflow.
- Shared size catalog: S Anak, M Anak, L Anak, XL Anak, S, M, L, XL, 2XL, 3XL, 4XL, 5XL, 6XL, 7XL, 8XL.
- Pattern mapping and automatic PowerClip for front, back, left sleeve, right sleeve, and optional collar.
- Geometry-based free-space nesting with configurable rotation.
- Unified Nopung Generator: name, number, name + number, object-only, double-name with shadow, and grouped name + number.
- Neo-brutalist interface inspired by Gumroad: restrained, clean, high contrast, functional, never ornamental or cluttered.

## Important implementation rules

1. Use C# for all application code. Target a Visual Studio Community-compatible Windows desktop solution.
2. Prefer .NET 10 Windows Forms unless repository-level compatibility constraints justify another C# desktop UI framework. Keep CorelDRAW integration behind an adapter.
3. Do not claim a feature is complete until it builds, has tests where feasible, and its CorelDRAW behavior has been verified on a Windows machine with a supported CorelDRAW installation.
4. Preserve production geometry and user documents. Never silently alter or delete source objects.
5. Keep Excel optional. All production workflows must have a manual/no-Excel path.
6. Do not use bounding-box-only placement as the final nesting algorithm for irregular garment pieces.
7. See `docs/MASTER_IMPLEMENTATION_PROMPT.md` for the full implementation brief and acceptance criteria.

## Repository status

This repository was initialized as an empty repository. The documents in this first commit define the implementation contract; they are not evidence that the complete desktop application has already been implemented.
