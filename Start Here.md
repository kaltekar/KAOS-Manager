# EVE-ALT Preview

**Alt Locator Tool**

## Project Overview

EVE-ALT Preview is an independent custom fork of EVE-X Preview, which is itself a fork of EVE-O Preview.

Starting repository is located at https://github.com/kaltekar/EVE-X-Preview

The project provides a window-management and preview utility for EVE Online players who operate multiple game clients. It allows users to manage and preview their EVE client windows through a consolidated interface.

The name **EVE-ALT Preview** has two meanings. "ALT" references alternate characters, a familiar concept in EVE Online, and stands for **Alt Locator Tool**, reflecting the application's role in locating, managing, and previewing client windows.

EVE-ALT Preview builds on the existing upstream implementation while establishing its own identity, branding, and direction for future development.

## Project Identity

- **Full name:** EVE-ALT Preview
- **Short name:** EVE-ALT
- **Backronym:** Alt Locator Tool
- **Application category:** EVE Online companion utility
- **Primary function:** EVE client-window management and previewing
- **Project type:** Independent community fork
- **Upstream lineage:** EVE-O Preview → EVE-X Preview → EVE-ALT Preview

## Purpose and Scope

EVE-ALT Preview is intended for EVE Online players who run multiple game clients and need a convenient way to locate, view, and manage those client windows.

The project should retain the core window-management and preview capabilities inherited from its upstream projects while allowing for independent maintenance, customization, and future improvements.

The application's purpose is **managing EVE client windows and previewing their contents**, not testing, designing, or editing the game's user-interface layouts.

The existing application's capabilities and behavior should be established by inspecting the source code. Do not assume features exist simply because they would be useful in a window manager.

### Core Objectives

1. Preserve the existing client-preview functionality.
2. Maintain and improve the management of EVE client windows.
3. Establish a distinct application identity under the EVE-ALT Preview name.
4. Provide a maintainable foundation for future enhancements.
5. Avoid unnecessary changes that could disrupt existing workflows.

## Branding and Visual Identity

EVE-ALT Preview should have a recognizable identity that distinguishes it from EVE-X Preview and EVE-O Preview without losing its connection to the original project lineage.

### Visual Direction

The visual identity should use a dark, understated science-fiction aesthetic inspired by EVE Online's technical interfaces and industrial design.

The desired presentation is:

- Dark and restrained, with carefully chosen accent colors.
- Technical and professional rather than flashy or overly decorative.
- Appropriate for a desktop utility used by experienced EVE Online players.
- Consistent across the application interface, window title, icon, splash screen, documentation, and release artifacts.

Avoid generic consumer-software styling, excessive decorative elements, and visual effects that interfere with readability.

### Naming Conventions

Use the following names consistently:

- **EVE-ALT Preview** for the full application name.
- **EVE-ALT** for the shortened product name.
- **Alt Locator Tool** as the backronym and explanatory subtitle.

Use the abbreviation ALT as the primary element when a compact icon or logo is appropriate. Use the full application name where sufficient space is available.

## Upstream Heritage and Attribution

The project's lineage is:

1. EVE-O Preview, the original upstream project.
2. EVE-X Preview, a fork of EVE-O Preview.
3. EVE-ALT Preview, this project's independent fork of EVE-X Preview.

Preserve appropriate upstream attribution, copyright notices, license files, and other required notices.

Do not remove or rewrite upstream references that are required for licensing, technical compatibility, or historical attribution. Branding should distinguish EVE-ALT Preview as its own project without obscuring the work on which it is based.

## Development Principles

### Preserve Existing Behavior

Understand the current implementation before making changes. Existing functionality should remain intact unless a deliberate change is required and its consequences are understood.

### Prefer Focused Changes

Avoid wholesale rewrites, architectural changes, or dependency replacements unless explicitly requested or justified by a concrete technical requirement.

### Maintain a Clear Project Identity

Use EVE-ALT Preview consistently in application-facing branding and project documentation. Keep internal identifiers and compatibility-sensitive names unchanged when modifying them could introduce regressions.

### Keep the Scope Focused

Prioritize locating, managing, and previewing EVE Online client windows. Do not treat UI layout design or layout testing as the application's purpose.

### Document Meaningful Changes

Keep documentation accurate regarding application capabilities, setup, limitations, and upstream heritage. Avoid claiming functionality that has not been verified in the codebase.

## Initial Instructions for the Coding Agent

Before modifying the project, inspect the existing repository and establish:

- The application architecture, programming language, and framework.
- The current build, packaging, and release processes.
- Existing dependencies and their purpose.
- The current window-management and preview functionality.
- The locations of application names, metadata, icons, splash screens, and other branding assets.
- The existing documentation, license files, and upstream attribution.
- Any compatibility-sensitive identifiers or settings that must remain stable.

After the initial inspection, identify the changes required to establish the EVE-ALT Preview identity consistently throughout the project.

Prefer a small, clearly defined branding migration before undertaking unrelated refactoring or feature work. Preserve existing functionality, follow the project's current conventions, and report any risks or uncertainties before making potentially disruptive changes.

Do not assume that every occurrence of EVE-X or EVE-O should be replaced. Preserve references that are technically necessary or required for attribution and licensing.

## Definition of Success

The initial project transition is successful when:

- The application is consistently identified as EVE-ALT Preview.
- The Alt Locator Tool backronym is documented accurately.
- The application's existing window-management and preview functionality remains operational.
- Branding is distinct from the upstream projects.
- Upstream heritage and licensing obligations remain intact.
- The repository is documented clearly enough to support continued independent development.

The objective is to establish EVE-ALT Preview as a recognizable, maintainable fork of the existing EVE client-preview software without sacrificing the functionality and history inherited from its predecessors.
