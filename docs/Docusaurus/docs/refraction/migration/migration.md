---
id: refraction-startup-migration
title: "Migrate Refraction startup from fee04052a to Next (#1222)"
sidebar_label: Startup migration
sidebar_position: 1
description: Remove two empty Refraction startup calls, keep Reservoir registrations and rebuild affected Blazor apps and libraries.
---

# Migrate Refraction startup from fee04052a to Next (#1222)

Use this guide to move from the pre-1.0 source at `fee04052a` to the Next API that removes both empty startup methods in [#1222](https://github.com/Gibbs-Morris/mississippi/issues/1222).

## Who should read this

Check Blazor apps and libraries that call either method below or reference its declaring class.

## Compatibility summary

Both methods returned the original service collection unchanged. They registered no theme, focus, motion or scene services.
Removing them breaks source and binary compatibility for callers. A standalone [Pane](../reference/pane.md) needs no replacement call.

## Breaking changes

- Refraction removed `Mississippi.Refraction.Client.Infrastructure.RefractionServiceCollectionExtensions` and its `AddRefraction()` method.
- Refraction removed `Mississippi.Refraction.Client.StateManagement.Infrastructure.RefractionPagesServiceCollectionExtensions` and its `AddRefractionPages()` method.

## Required preparation

Save the current source and package versions for rollback. Find calls, static references and imports in apps and libraries.

## Upgrade sequence

1. Remove both calls wherever they appear. Remove imports used only for these classes.
2. Update the Refraction references and rebuild every affected library and app.
3. Deploy the rebuilt callers with the new assemblies. Older binaries that reference the removed APIs cannot use them.

## Code and configuration changes

Keep existing app services and Reservoir registrations. For example, keep the [counter scene's store, feature and reducer](https://github.com/Gibbs-Morris/mississippi/blob/fee04052add182a840428ae1f18c17371d17402f/tests/Refraction.Client.StateManagement.L0Tests/Scenes/SceneBaseRenderingTests.cs).

```diff
-services.AddRefraction();
-services.AddRefractionPages();
 services.AddReservoir()
     .AddFeatureState<SceneRenderingState>(feature =>
         feature.AddReducer<IncrementSceneCounterAction, SceneRenderingReducer>());
```

The example's reducer increments the counter on `IncrementSceneCounterAction`. Use your app's own state, actions and reducers.

## Data, state, and serialization implications

The removal changes no configuration keys, stored data, wire formats or serialization contracts.

## Validation

Build each affected project. Check that the pane renders and that dispatching an action updates the scene. The example counter should change from 0 to 1.

## Rollback

Restore the saved source and package versions together, rebuild and redeploy. No data restore is needed for this change.

## Related release notes and reference

- [Render a standalone pane](../getting-started/getting-started.md)
- [Register a Reservoir feature](../../reservoir/how-to/create-feature.md)
