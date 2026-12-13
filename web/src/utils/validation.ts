/** Mirrors Conbase.Application.Auth.PasswordPolicy (server re-validates). */
export function checkPassword(pw: string): string | null {
  if (pw.length < 10) return 'Mật khẩu tối thiểu 10 ký tự.';
  if (!/[a-z]/.test(pw) || !/[A-Z]/.test(pw) || !/\d/.test(pw) || !/[^A-Za-z0-9]/.test(pw)) return 'Mật khẩu cần chữ hoa, chữ thường, chữ số và ký tự đặc biệt.';
  return null;
}
