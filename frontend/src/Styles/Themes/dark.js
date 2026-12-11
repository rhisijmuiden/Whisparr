// Whisparr "Afterglow" dark theme.
// Source of truth for these values: docs/brand/tokens.json (see docs/brand/README.md).

const ink = '#0b0b12';
const surface1 = '#101019';
const surface2 = '#15151f';
const surface3 = '#1c1c29';
const surface4 = '#252536';
const hairline = 'rgba(255, 255, 255, 0.07)';
const hairlineStrong = 'rgba(255, 255, 255, 0.12)';

const rose = '#ff4f9a';
const roseLight = '#ff7ab4';
const orchid = '#c13cf0';
const violet = '#8b5cf6';
const violetDeep = '#7c3aed';
const lilac = '#b9a3ff';

const text = '#e6e6f0';
const textMuted = '#a1a1b5';
const textDim = '#6b6b80';

const success = '#22c55e';
const warning = '#f59e0b';
const danger = '#f43f5e';
const info = '#38bdf8';

const black = '#000';
const white = '#fff';
const offWhite = '#f6f5fb';
const darkGray = '#888';
const mediumGray = '#999';
const gray = '#adadad';
const lightGray = '#ddd';

module.exports = {
  textColor: text,
  defaultColor: text,
  disabledColor: textDim,
  dimColor: textDim,
  black,
  white,
  offWhite,
  primaryColor: violet,
  selectedColor: '#fbbf24',
  successColor: success,
  dangerColor: danger,
  warningColor: warning,
  infoColor: info,
  purple: violet,
  pink: rose,
  whisparrPink: rose,
  sonarrBlue: rose,
  helpTextColor: textMuted,
  darkGray,
  gray,
  lightGray,
  mediumGray,

  // Brand

  brandRose: rose,
  brandOrchid: orchid,
  brandViolet: violet,
  brandGradient: `linear-gradient(135deg, ${rose} 0%, ${orchid} 55%, #6d3bff 100%)`,
  brandGlow: 'rgba(193, 60, 240, 0.35)',
  surface1,
  surface2,
  surface3,
  surface4,
  hairline,
  hairlineStrong,
  radiusSmall: '6px',
  radiusMedium: '10px',
  radiusLarge: '14px',
  elevation1: '0 1px 2px rgba(0, 0, 0, 0.4)',
  elevation2: '0 8px 24px -8px rgba(0, 0, 0, 0.6), 0 2px 6px rgba(0, 0, 0, 0.35)',
  elevation3: '0 24px 64px -16px rgba(0, 0, 0, 0.75), 0 0 0 1px rgba(255, 255, 255, 0.06)',
  focusRing: '0 0 0 3px rgba(139, 92, 246, 0.45)',

  // Theme Colors

  themePink: rose,
  themeAlternatePink: roseLight,
  themeRed: danger,
  themeDarkColor: surface1,
  themeLightColor: surface3,
  pageBackground: ink,
  pageFooterBackground: surface1,

  torrentColor: success,
  usenetColor: info,

  // Labels
  inverseLabelColor: surface4,
  inverseLabelTextColor: text,
  disabledLabelColor: '#4a4a5c',
  infoTextColor: white,

  // Links
  defaultLinkHoverColor: white,
  linkColor: lilac,
  linkHoverColor: '#d6caff',

  // Header
  pageHeaderBackgroundColor: 'rgba(16, 16, 25, 0.82)',

  // Sidebar

  sidebarColor: textMuted,
  sidebarBackgroundColor: surface1,
  sidebarActiveBackgroundColor: 'rgba(255, 79, 154, 0.08)',

  // Toolbar
  toolbarColor: text,
  toolbarBackgroundColor: 'rgba(16, 16, 25, 0.7)',
  toolbarMenuItemBackgroundColor: surface3,
  toolbarMenuItemHoverBackgroundColor: surface4,
  toolbarLabelColor: textMuted,

  // Accents
  borderColor: hairlineStrong,
  inputBorderColor: hairlineStrong,
  inputBoxShadowColor: 'rgba(0, 0, 0, 0)',
  inputFocusBorderColor: violet,
  inputFocusBoxShadowColor: 'rgba(139, 92, 246, 0.35)',
  inputErrorBorderColor: danger,
  inputErrorBoxShadowColor: 'rgba(244, 63, 94, 0.35)',
  inputWarningBorderColor: warning,
  inputWarningBoxShadowColor: 'rgba(245, 158, 11, 0.35)',
  colorImpairedGradient: '#5c5c70',
  colorImpairedGradientDark: '#2e2e3e',
  colorImpairedDangerGradient: '#c9304b',
  colorImpairedWarningGradient: '#c77f08',
  colorImpairedPrimaryGradient: '#6e44d8',
  colorImpairedGrayGradient: '#8a8aa0',

  //
  // Buttons

  defaultButtonTextColor: text,
  defaultBackgroundColor: surface3,
  defaultBorderColor: hairlineStrong,
  defaultHoverBackgroundColor: surface4,
  defaultHoverBorderColor: 'rgba(255, 255, 255, 0.2)',

  primaryBackgroundColor: violet,
  primaryBorderColor: violet,
  primaryHoverBackgroundColor: violetDeep,
  primaryHoverBorderColor: violetDeep,

  successBackgroundColor: '#16a34a',
  successBorderColor: '#16a34a',
  successHoverBackgroundColor: '#15803d',
  successHoverBorderColor: '#15803d',

  warningBackgroundColor: '#d97706',
  warningBorderColor: '#d97706',
  warningHoverBackgroundColor: '#b45309',
  warningHoverBorderColor: '#b45309',

  dangerBackgroundColor: '#e11d48',
  dangerBorderColor: '#e11d48',
  dangerHoverBackgroundColor: '#be123c',
  dangerHoverBorderColor: '#be123c',

  iconButtonDisabledColor: '#4a4a5c',
  iconButtonHoverColor: rose,
  iconButtonHoverLightColor: text,

  //
  // Modal

  modalBackdropBackgroundColor: 'rgba(5, 5, 10, 0.7)',
  modalBackgroundColor: surface2,
  modalCloseButtonHoverColor: rose,

  //
  // Menu
  menuItemColor: text,
  menuItemHoverColor: white,
  menuItemHoverBackgroundColor: surface4,

  //
  // Toolbar

  toobarButtonHoverColor: rose,
  toobarButtonSelectedColor: rose,

  //
  // Scroller

  scrollbarBackgroundColor: '#34344a',
  scrollbarHoverBackgroundColor: '#4a4a66',

  //
  // Card

  cardBackgroundColor: surface2,
  cardShadowColor: 'rgba(0, 0, 0, 0.45)',
  cardAlternateBackgroundColor: surface3,
  cardCenterBackgroundColor: surface1,

  //
  // Alert

  alertDangerBorderColor: 'rgba(244, 63, 94, 0.45)',
  alertDangerBackgroundColor: 'rgba(244, 63, 94, 0.1)',
  alertDangerColor: '#fecdd3',

  alertInfoBorderColor: 'rgba(56, 189, 248, 0.4)',
  alertInfoBackgroundColor: 'rgba(56, 189, 248, 0.08)',
  alertInfoColor: '#c7ecfd',

  alertSuccessBorderColor: 'rgba(34, 197, 94, 0.4)',
  alertSuccessBackgroundColor: 'rgba(34, 197, 94, 0.08)',
  alertSuccessColor: '#c9f5d9',

  alertWarningBorderColor: 'rgba(245, 158, 11, 0.45)',
  alertWarningBackgroundColor: 'rgba(245, 158, 11, 0.1)',
  alertWarningColor: '#fde7b8',

  //
  // Slider

  sliderAccentColor: violet,

  //
  // Form

  inputBackgroundColor: surface1,
  inputReadOnlyBackgroundColor: ink,
  inputHoverBackgroundColor: 'rgba(255, 255, 255, 0.08)',
  inputSelectedBackgroundColor: 'rgba(139, 92, 246, 0.14)',
  inputIconContainerBackgroundColor: surface3,
  advancedFormLabelColor: warning,
  disabledCheckInputColor: '#4a4a5c',
  disabledInputColor: textDim,

  //
  // Popover

  popoverTitleBackgroundColor: surface3,
  popoverTitleBorderColor: hairline,
  popoverBodyBackgroundColor: surface2,
  popoverShadowColor: 'rgba(0, 0, 0, 0.55)',
  popoverArrowBorderColor: surface2,

  popoverTitleBackgroundInverseColor: surface4,
  popoverTitleBorderInverseColor: hairlineStrong,
  popoverShadowInverseColor: 'rgba(0, 0, 0, 0.55)',
  popoverArrowBorderInverseColor: surface4,

  //
  // Calendar

  calendarTodayBackgroundColor: 'rgba(139, 92, 246, 0.16)',
  calendarBackgroundColor: surface2,
  calendarBorderColor: hairline,
  calendarTextDim: text,
  calendarTextDimAlternate: white,

  //
  // Table

  tableRowHoverBackgroundColor: 'rgba(255, 255, 255, 0.035)',

  //
  // Series

  addSeriesBackgroundColor: surface2,
  seriesBackgroundColor: surface2,
  searchIconContainerBackgroundColor: surface3,
  collapseButtonBackgroundColor: surface2,

  //
  // Season

  seasonBackgroundColor: surface2,
  episodesBackgroundColor: surface1,

  //
  // misc

  progressBarFrontTextColor: white,
  progressBarBackTextColor: white,
  progressBarBackgroundColor: surface4,
  logEventsBackgroundColor: surface2
};
