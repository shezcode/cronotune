import { HttpErrorResponse } from '@angular/common/http';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { Auth } from './auth';

async function setup() {
  const auth = {
    login: vi.fn().mockResolvedValue(undefined),
    register: vi.fn().mockResolvedValue(undefined),
    isRegistered: signal(false),
  };
  TestBed.configureTestingModule({
    imports: [Auth],
    providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
  });
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
  const fixture = TestBed.createComponent(Auth);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;

  const q = <T extends HTMLElement>(testId: string) =>
    el.querySelector<T>(`[data-testid="${testId}"]`);
  const type = async (testId: string, value: string) => {
    const input = q<HTMLInputElement>(testId)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  const submit = async () => {
    q<HTMLButtonElement>('auth-submit')!.click();
    await fixture.whenStable();
  };
  const tab = async (name: 'login' | 'register') => {
    q<HTMLButtonElement>(`tab-${name}`)!.click();
    await fixture.whenStable();
  };
  const alerts = () => [...el.querySelectorAll('[role="alert"]')].map((a) => a.textContent?.trim());

  return { fixture, el, auth, navigate, q, type, submit, tab, alerts };
}

const httpError = (status: number) => new HttpErrorResponse({ status });

describe('Auth', () => {
  it('opens on the log in tab, without a display name field', async () => {
    const { el, q } = await setup();
    expect(q('tab-login')!.getAttribute('aria-selected')).toBe('true');
    expect(q('tab-register')!.getAttribute('aria-selected')).toBe('false');
    expect(el.querySelector('h1')!.textContent).toContain('Welcome back');
    expect(q('auth-name')).toBeNull();
  });

  it('the register tab adds the display name and the password rule', async () => {
    const { el, q, tab } = await setup();
    await tab('register');
    expect(q('tab-register')!.getAttribute('aria-selected')).toBe('true');
    expect(el.querySelector('h1')!.textContent).toContain('Create an account');
    expect(q('auth-name')).not.toBeNull();
    expect(el.textContent).toContain(
      'At least 8 characters, with an uppercase letter, a lowercase letter and a number.',
    );
  });

  it('moves between tabs with the arrow keys', async () => {
    const { fixture, q } = await setup();
    q('tab-login')!.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }),
    );
    await fixture.whenStable();
    expect(q('tab-register')!.getAttribute('aria-selected')).toBe('true');
    expect(document.activeElement).toBe(q('tab-register'));
  });

  it('flags empty fields on submit and sends nothing', async () => {
    const { auth, q, submit, alerts } = await setup();
    await submit();
    expect(alerts()).toEqual(['✕ Enter a valid email address.', '✕ Enter your password.']);
    expect(q('auth-email')!.getAttribute('aria-invalid')).toBe('true');
    expect(q('auth-password')!.getAttribute('aria-invalid')).toBe('true');
    expect(auth.login).not.toHaveBeenCalled();
  });

  it('logs in and goes to /play', async () => {
    const { auth, navigate, type, submit } = await setup();
    await type('auth-email', ' ann@example.com ');
    await type('auth-password', 'Hunter22');
    await submit();
    expect(auth.login).toHaveBeenCalledWith('ann@example.com', 'Hunter22');
    expect(navigate).toHaveBeenCalledWith(['/play']);
  });

  it('says so when the credentials are wrong', async () => {
    const { auth, navigate, type, submit, alerts } = await setup();
    auth.login.mockRejectedValue(httpError(401));
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'wrong-pass');
    await submit();
    expect(alerts()).toContain('✕ Wrong email or password.');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('says something went wrong for any other failure', async () => {
    const { auth, type, submit, alerts } = await setup();
    auth.login.mockRejectedValue(httpError(0));
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'Hunter22');
    await submit();
    expect(alerts()).toContain('✕ Something went wrong. Please try again.');
  });

  it('checks the display name and the 8-character password when registering', async () => {
    const { auth, tab, type, submit, alerts } = await setup();
    await tab('register');
    await type('auth-name', ' ');
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'short');
    await submit();
    expect(alerts()).toEqual([
      '✕ Use 2–32 characters for your display name.',
      '✕ Use at least 8 characters.',
    ]);
    expect(auth.register).not.toHaveBeenCalled();
  });

  it('registers, logs in with the same credentials and goes to /play', async () => {
    const { auth, navigate, tab, type, submit } = await setup();
    await tab('register');
    await type('auth-name', ' Ann ');
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'Hunter22');
    await submit();
    expect(auth.register).toHaveBeenCalledWith('ann@example.com', 'Hunter22', 'Ann');
    expect(auth.login).toHaveBeenCalledWith('ann@example.com', 'Hunter22');
    expect(navigate).toHaveBeenCalledWith(['/play']);
  });

  it('when the account is created but logging in fails, moves to log in and keeps the email', async () => {
    const { auth, navigate, q, tab, type, submit, alerts } = await setup();
    auth.login.mockRejectedValue(httpError(0));
    await tab('register');
    await type('auth-name', 'Ann');
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'Hunter22');
    await submit();
    expect(q('tab-login')!.getAttribute('aria-selected')).toBe('true');
    expect(q<HTMLInputElement>('auth-email')!.value).toBe('ann@example.com');
    expect(alerts()).toContain('✕ Your account was created. Log in to continue.');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('asks for the character mix the server requires when registering', async () => {
    const { auth, tab, type, submit, alerts } = await setup();
    await tab('register');
    await type('auth-name', 'Ann');
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'hunter22');
    await submit();
    expect(alerts()).toEqual(['✕ Add an uppercase letter.']);

    await type('auth-password', 'HUNTER22');
    expect(alerts()).toEqual(['✕ Add a lowercase letter.']);

    await type('auth-password', 'Hunterhunter');
    expect(alerts()).toEqual(['✕ Add a number.']);
    expect(auth.register).not.toHaveBeenCalled();
  });

  it('only asks for a password on log in, whatever its mix', async () => {
    const { auth, type, submit } = await setup();
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'old');
    await submit();
    expect(auth.login).toHaveBeenCalledWith('ann@example.com', 'old');
  });

  it("shows the server's reason for a rejected registration", async () => {
    const { auth, tab, type, submit, alerts } = await setup();
    auth.register.mockRejectedValue(
      new HttpErrorResponse({
        status: 400,
        error: { errors: { InvalidEmail: ["Email 'ann@example.c' is invalid."] } },
      }),
    );
    await tab('register');
    await type('auth-name', 'Ann');
    await type('auth-email', 'ann@example.c');
    await type('auth-password', 'Hunter22');
    await submit();
    expect(alerts()).toContain('✕ Check your account details and password requirements.');
    expect(auth.login).not.toHaveBeenCalled();
  });

  it('says so when the email is already registered', async () => {
    const { auth, tab, type, submit, alerts } = await setup();
    auth.register.mockRejectedValue(httpError(409));
    await tab('register');
    await type('auth-name', 'Ann');
    await type('auth-email', 'ann@example.com');
    await type('auth-password', 'Hunter22');
    await submit();
    expect(alerts()).toContain('✕ That email is already registered.');
  });

  it('shows and hides the password', async () => {
    const { fixture, q } = await setup();
    const toggle = q<HTMLButtonElement>('toggle-password')!;
    expect(q<HTMLInputElement>('auth-password')!.type).toBe('password');
    expect(toggle.getAttribute('aria-label')).toBe('Show password');

    toggle.click();
    await fixture.whenStable();

    expect(q<HTMLInputElement>('auth-password')!.type).toBe('text');
    expect(toggle.getAttribute('aria-label')).toBe('Hide password');
  });
});
