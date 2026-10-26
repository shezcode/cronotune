/**
 * The server's Identity password rules: Program.cs sets `RequiredLength = 8` and turns off
 * `RequireNonAlphanumeric`; the digit, lowercase and uppercase rules keep Identity's defaults.
 */
export const PASSWORD_HINT = $localize`At least 8 characters, with an uppercase letter, a lowercase letter and a number.`;

/** What a new password is missing, first problem first, or null when the server will accept it. */
export function passwordProblem(password: string): string | null {
  if (password.length < 8) return $localize`Use at least 8 characters.`;
  if (!/[A-Z]/.test(password)) return $localize`Add an uppercase letter.`;
  if (!/[a-z]/.test(password)) return $localize`Add a lowercase letter.`;
  if (!/[0-9]/.test(password)) return $localize`Add a number.`;
  return null;
}
