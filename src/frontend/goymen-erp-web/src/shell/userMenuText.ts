/** A-PG4: the user menu in the top bar (Turkish user texts; the switch label is the one SINAN-CEVAP #1189 names). */
export const USER_MENU_TEXT = {
  /** The button's accessible name: the signed-in user's name, then what it opens. */
  button: (displayName: string) => `${displayName} — kullanıcı menüsü`,
  panelLabel: 'Kullanıcı menüsü',
  glassSwitch: 'Görünüm: Cam efekti',
  glassOn: 'Açık',
  glassOff: 'Kapalı',
  glassHint:
    'Menüler, komut paleti ve pencereler yarı saydam görünür. Tablolar, formlar, tutarlar ve uyarılar opak kalır. Cihazınızda saydamlık azaltılmışsa ya da yüksek kontrast açıksa görünüm opak kalır. Seçim yalnız bu tarayıcıda saklanır.',
} as const
