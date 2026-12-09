/** The shared Turkish words of the help bubble (`HelpTip`). */
export const HELP_TIP_TEXT = {
  /** The button's accessible name: "Yardım: <konu>". */
  open: (subject: string) => `Yardım: ${subject}`,
} as const
