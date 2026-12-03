---
name: Khorshid
description: A Persian calendar and meeting agenda for the Windows tray and desktop.
colors:
  surface-light: "#F9F9F9"
  text-light: "#1A1A1A"
  muted-light: "#6E6E6E"
  accent-light: "#0067C0"
  on-accent-light: "#FFFFFF"
  surface-dark: "#202020"
  text-dark: "#F0F0F0"
  muted-dark: "#9B9B9B"
  accent-dark: "#4CC2FF"
  on-accent-dark: "#0A0A0A"
typography:
  button:
    fontFamily: "Vazirmatn, Segoe UI"
    fontSize: "12px"
    fontWeight: 400
rounded:
  pill: "999px"
components:
  button:
    rounded: "{rounded.pill}"
    height: "32px"
    typography: "{typography.button}"
---

## Overview

Khorshid is a compact Persian calendar for checking dates and joining meetings at a glance. The tray popup and desktop widget share the same button component and follow the Windows light or dark app theme.

## Colors

Use the neutral surface, text, and muted tokens for outlined buttons. Use the blue accent and its paired foreground for the main **ورود به گوگل میت** action in a compact event card. Repeatable Meet actions inside the daily list use the outline treatment.

## Typography

Use Vazirmatn when installed, with Segoe UI as the fallback. Center Persian button labels and keep them legible at the Windows display scale. Give chevron controls Persian accessible names.

## Shapes

Use a fully rounded pill for every in-app button. The renderer sets the radius to half the shorter side of the button, so square month-navigation controls become circles. Button height is 32 logical pixels, scaled for the display.

## Components

Use `PillButton` in [Khorshid.cs](Khorshid.cs) for Today, month navigation, Events, Close, and Google Meet in the popup or widget. Outline and accent treatments share the same shape, sizing, hover and pressed feedback, and visible keyboard focus. The Windows tray and widget context menus use native menu items.
