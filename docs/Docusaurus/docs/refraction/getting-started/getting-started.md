---
id: refraction-getting-started
title: Refraction Getting Started
sidebar_label: Getting Started
sidebar_position: 1
description: Render a Refraction pane in Blazor without registering services and learn when a page needs Reservoir.
---

# Refraction Getting Started

Render an order status in a Blazor page without adding any startup code.

## What you will build

A [Pane](../reference/pane.md) displays a heading and a message supplied by its parent.

## Prerequisites

Use an existing .NET 11 Blazor app with a page you can open.

## Install

Install `Mississippi.Refraction.Client` through NuGet. Match the version of any other Mississippi packages in your app. Leave `Program.cs` unchanged.

This guide covers the unreleased **Next** build. We verified the example with a prerelease package from a local feed.

You only need a repository checkout to build from source. For that option, reference `src/Refraction.Client/Refraction.Client.csproj` directly.

## Run the sample

Add the import and markup to your page's `.razor` file, then run the app and open that page.

```razor
@using Mississippi.Refraction.Client.Components.Organisms

<Pane Title="Order status">Ready to ship.</Pane>
```

## Verify it works

Look for the **Order status** heading with **Ready to ship.** beneath it.

## What happened

Blazor passes the heading as `Title` and the message as `ChildContent`. The pane needs no Refraction services or state store.

A page derived from `SceneBase<TState>` in `Mississippi.Refraction.Client.StateManagement` needs an `IStore` and its feature state.
When setting up [Reservoir](../../reservoir/getting-started/getting-started.md) directly, `services.AddReservoir()` from `Mississippi.Reservoir.Core` supplies a scoped store by default.
Use `AddFeatureState<TState>(...)` on the returned builder to register the state and the reducers that handle its actions.

## Summary

Use `Mississippi.Refraction.Client` alone for this pane. Keep state registration in the app that owns the data.

## Next Steps

- [Create a Reservoir feature](../../reservoir/how-to/create-feature.md) to connect actions to state changes.
- [Explore Refraction in LightSpeed](./lightspeed.md) for the interactive component gallery.
- [Review Refraction packages and components](../reference/reference.md).
- [Migrate an existing app's startup code](../migration/migration.md).
