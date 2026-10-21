import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import {
  form,
  FormField,
  FormRoot,
  maxLength,
  TreeValidationResult,
  validate,
} from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { normalizePlayerName } from '../../core/auth/player-name.service';
import { PASSWORD_HINT, passwordProblem } from '../../core/auth/password-rules';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';
import { Input } from '../../shared/ui/input/input';

type Mode = 'login' | 'register';

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** /login: log in to, or register, an account. Guests never need it; play works without one. */
@Component({
  selector: 'app-auth',
  imports: [SiteHeader, SiteFooter, FormRoot, FormField, RouterLink, Button, Input],
  styleUrl: './auth.css',
  template: `
    <app-site-header />
    <main class="auth">
      <div class="tabs" role="tablist" aria-label="Account">
        <button
          #loginTab
          type="button"
          role="tab"
          id="tab-login"
          data-testid="tab-login"
          aria-controls="auth-panel"
          [attr.aria-selected]="isLogin()"
          [attr.tabindex]="isLogin() ? 0 : -1"
          (click)="setMode('login')"
          (keydown)="onTabKey($event, loginTab, registerTab)"
        >
          Log in
        </button>
        <button
          #registerTab
          type="button"
          role="tab"
          id="tab-register"
          data-testid="tab-register"
          aria-controls="auth-panel"
          [attr.aria-selected]="!isLogin()"
          [attr.tabindex]="isLogin() ? -1 : 0"
          (click)="setMode('register')"
          (keydown)="onTabKey($event, loginTab, registerTab)"
        >
          Register
        </button>
      </div>

      <div id="auth-panel" role="tabpanel" [attr.aria-labelledby]="'tab-' + mode()">
        <form class="panel" novalidate [formRoot]="authForm">
          <div class="intro">
            <h1>{{ isLogin() ? 'Welcome back' : 'Create an account' }}</h1>
            <p>
              {{ isLogin() ? 'Log in to keep your stats.' : 'Save your stats from every game.' }}
            </p>
          </div>

          @if (!isLogin()) {
            <div class="field">
              <label for="auth-name">Display name</label>
              <input
                appInput
                id="auth-name"
                data-testid="auth-name"
                autocomplete="nickname"
                placeholder="Shown to other players"
                [formField]="authForm.displayName"
                [attr.aria-invalid]="errorOf(authForm.displayName) ? 'true' : null"
                [attr.aria-describedby]="errorOf(authForm.displayName) ? 'auth-name-error' : null"
              />
              @if (errorOf(authForm.displayName); as message) {
                <p class="alert" id="auth-name-error" role="alert">✕ {{ message }}</p>
              }
            </div>
          }

          <div class="field">
            <label for="auth-email">Email</label>
            <input
              appInput
              id="auth-email"
              data-testid="auth-email"
              type="email"
              autocomplete="email"
              placeholder="you@example.com"
              [formField]="authForm.email"
              [attr.aria-invalid]="errorOf(authForm.email) ? 'true' : null"
              [attr.aria-describedby]="errorOf(authForm.email) ? 'auth-email-error' : null"
            />
            @if (errorOf(authForm.email); as message) {
              <p class="alert" id="auth-email-error" role="alert">✕ {{ message }}</p>
            }
          </div>

          <div class="field">
            <label for="auth-password">Password</label>
            <div class="password">
              <input
                appInput
                id="auth-password"
                data-testid="auth-password"
                [type]="showPassword() ? 'text' : 'password'"
                [autocomplete]="isLogin() ? 'current-password' : 'new-password'"
                [formField]="authForm.password"
                [attr.aria-invalid]="errorOf(authForm.password) ? 'true' : null"
                [attr.aria-describedby]="passwordDescription()"
              />
              <button
                type="button"
                class="reveal"
                data-testid="toggle-password"
                [attr.aria-label]="showPassword() ? 'Hide password' : 'Show password'"
                (click)="togglePassword()"
              >
                {{ showPassword() ? 'Hide' : 'Show' }}
              </button>
            </div>
            @if (!isLogin()) {
              <p class="hint" id="auth-password-hint">{{ passwordHint }}</p>
            }
            @if (errorOf(authForm.password); as message) {
              <p class="alert" id="auth-password-error" role="alert">✕ {{ message }}</p>
            }
          </div>

          @if (serverError(); as message) {
            <p class="alert" role="alert">✕ {{ message }}</p>
          }

          <button
            appButton
            type="submit"
            variant="primary"
            size="lg"
            class="submit"
            data-testid="auth-submit"
            [disabled]="authForm().submitting()"
          >
            {{ submitLabel() }}
          </button>
        </form>
      </div>

      <a class="guest" routerLink="/play">Or play without an account →</a>
    </main>
    <app-site-footer />
  `,
})
export class Auth {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly passwordHint = PASSWORD_HINT;
  protected readonly mode = signal<Mode>('login');
  protected readonly isLogin = computed(() => this.mode() === 'login');
  protected readonly showPassword = signal(false);
  /** Failures from the server. Not form errors, because those would block a plain retry. */
  protected readonly serverError = signal<string | null>(null);

  protected readonly authForm = form(
    signal({ displayName: '', email: '', password: '' }),
    (path) => {
      maxLength(path.displayName, 32);
      validate(path.displayName, ({ value }) =>
        this.isLogin() || normalizePlayerName(value())
          ? null
          : { kind: 'invalid-name', message: 'Use 2–32 characters for your display name.' },
      );
      validate(path.email, ({ value }) =>
        EMAIL.test(value().trim())
          ? null
          : { kind: 'invalid-email', message: 'Enter a valid email address.' },
      );
      validate(path.password, ({ value }) => {
        if (!value()) return { kind: 'required', message: 'Enter your password.' };
        const problem = this.isLogin() ? null : passwordProblem(value());
        if (problem) return { kind: 'weak-password', message: problem };
        return null;
      });
    },
    { submission: { action: (f) => this.submit(f().value()) } },
  );

  protected readonly submitLabel = computed(() => {
    if (this.authForm().submitting()) return this.isLogin() ? 'Logging in…' : 'Creating account…';
    return this.isLogin() ? 'Log in' : 'Create account';
  });

  protected readonly passwordDescription = computed(
    () =>
      [
        this.isLogin() ? null : 'auth-password-hint',
        this.errorOf(this.authForm.password) ? 'auth-password-error' : null,
      ]
        .filter(Boolean)
        .join(' ') || null,
  );

  /** The first error of a field once the user has left it or tried to submit. */
  protected errorOf(field: typeof this.authForm.email): string | null {
    const state = field();
    return state.touched() ? (state.errors()[0]?.message ?? null) : null;
  }

  protected setMode(mode: Mode): void {
    if (mode === this.mode()) return;
    this.mode.set(mode);
    this.serverError.set(null);
    this.authForm().reset();
  }

  /** Arrow keys switch between the two tabs, Home and End jump to the first and last (ARIA tabs pattern). */
  protected onTabKey(event: KeyboardEvent, loginTab: HTMLElement, registerTab: HTMLElement): void {
    const other: Mode = this.isLogin() ? 'register' : 'login';
    const next: Mode | null =
      event.key === 'ArrowLeft' || event.key === 'ArrowRight'
        ? other
        : event.key === 'Home'
          ? 'login'
          : event.key === 'End'
            ? 'register'
            : null;
    if (!next) return;
    event.preventDefault();
    this.setMode(next);
    (next === 'login' ? loginTab : registerTab).focus();
  }

  protected togglePassword(): void {
    this.showPassword.update((shown) => !shown);
  }

  private async submit(value: {
    displayName: string;
    email: string;
    password: string;
  }): Promise<TreeValidationResult> {
    this.serverError.set(null);
    const email = value.email.trim();
    if (!this.isLogin()) {
      try {
        await this.auth.register(email, value.password, normalizePlayerName(value.displayName)!);
      } catch (e) {
        this.serverError.set(this.messageFor(e));
        return null;
      }
    }
    try {
      await this.auth.login(email, value.password);
      await this.router.navigate(['/play']);
    } catch (e) {
      if (this.isLogin()) {
        this.serverError.set(this.messageFor(e));
      } else {
        // The account exists now, so registering again would only answer 409: send them to log in.
        this.setMode('login');
        this.serverError.set('Your account was created. Log in to continue.');
      }
    }
    return null;
  }

  private messageFor(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      if (error.status === 401) return 'Wrong email or password.';
      if (error.status === 409) return 'That email is already registered.';
      // A ValidationProblem from Identity: its rules (e.g. on passwords) can be stricter than ours.
      const reasons: unknown = error.status === 400 ? error.error?.errors : null;
      const first =
        reasons && typeof reasons === 'object' ? Object.values(reasons).flat()[0] : null;
      if (typeof first === 'string') return first;
    }
    return 'Something went wrong. Please try again.';
  }
}
