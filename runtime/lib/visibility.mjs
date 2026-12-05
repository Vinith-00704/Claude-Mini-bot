// Overlay visibility.
//
// Whether the character is shown is the configuration's `visible`. Hiding only
// hides the character. The capture indicator is computed from the permissions
// alone, so it cannot be hidden by anything here: while any capture runs,
// `indicator.visible` is true whether the character is shown or not.

export const isVisible = config => config.visible === true

// `standby` is the microphone open for the bot's name alone: the overlay shows it with a smaller mark of its own,
// which is no more the character's to hide than the rest of the indicator. `live` is Talk live streaming the microphone to
// Gemini: it shows as the microphone in use, like any other capture.
export const indicatorFor = (permissions, standby = false, live = false) => {
  const kinds = permissions.activeKinds()
  if (live && !kinds.includes('microphone')) kinds.push('microphone')
  return { visible: kinds.length > 0, kinds, standby }
}
