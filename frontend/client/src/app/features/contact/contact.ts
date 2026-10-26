import { DOCUMENT } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { form, FormField, FormRoot, TreeValidationResult, validate } from '@angular/forms/signals';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';
import { Button } from '../../shared/ui/button/button';
import { Input } from '../../shared/ui/input/input';
import { Panel } from '../../shared/ui/panel/panel';

// shortcut: there is no backend yet, so the form opens the visitor's mail client; swap for an endpoint once one exists.
const CONTACT_EMAIL = 'contact@cronotune.com';
const ISSUES_URL = 'https://github.com/shezcode/cronotune/issues';
// Mail clients and browsers drop mailto: URLs much past 2000 characters, counted after encoding.
const MAILTO_MAX = 2000;

const TOPICS = [
  $localize`Bug report`,
  $localize`Feedback`,
  $localize`Takedown request`,
  $localize`Something else`,
];

/** /contact: a form that drafts an email to the Cronotune address. */
@Component({
  selector: 'app-contact',
  imports: [SiteHeader, SiteFooter, FormRoot, FormField, Button, Input, Panel],
  styleUrl: './contact.css',
  template: `
    <app-site-header />
    <main class="contact">
      <header class="intro">
        <p class="eyebrow" i18n>Say hello</p>
        <h1 i18n>Contact</h1>
        <p i18n>Found a bug, have an idea, or need a track taken down? Write to us.</p>
      </header>

      <form appPanel size="lg" class="panel" novalidate [formRoot]="contactForm">
        <div class="field">
          <label for="contact-name" i18n>Your name</label>
          <input
            appInput
            id="contact-name"
            data-testid="contact-name"
            autocomplete="name"
            [formField]="contactForm.name"
            [attr.aria-invalid]="errorOf(contactForm.name) ? 'true' : null"
            [attr.aria-describedby]="errorOf(contactForm.name) ? 'contact-name-error' : null"
          />
          @if (errorOf(contactForm.name); as message) {
            <p class="alert" id="contact-name-error" role="alert">✕ {{ message }}</p>
          }
        </div>

        <div class="field">
          <label for="contact-topic" i18n>Topic</label>
          <select
            appInput
            id="contact-topic"
            data-testid="contact-topic"
            [formField]="contactForm.topic"
          >
            @for (topic of topics; track topic) {
              <option [value]="topic">{{ topic }}</option>
            }
          </select>
        </div>

        <div class="field">
          <label for="contact-message" i18n>Message</label>
          <textarea
            appInput
            id="contact-message"
            data-testid="contact-message"
            rows="6"
            [formField]="contactForm.message"
            [attr.aria-invalid]="errorOf(contactForm.message) ? 'true' : null"
            [attr.aria-describedby]="errorOf(contactForm.message) ? 'contact-message-error' : null"
          ></textarea>
          @if (errorOf(contactForm.message); as message) {
            <p class="alert" id="contact-message-error" role="alert">✕ {{ message }}</p>
          }
        </div>

        <button
          appButton
          type="submit"
          variant="primary"
          size="lg"
          class="submit"
          data-testid="contact-submit"
        >
          <ng-container i18n>Write the email</ng-container>
        </button>

        <!-- Always in the DOM so screen readers announce the text when it appears. -->
        <p class="status" data-testid="contact-status" role="status">
          @if (drafted()) {
            <ng-container i18n
              >✓ Your email app should open with the message ready to send.</ng-container
            >
          }
        </p>
      </form>

      <p class="direct" i18n>
        Prefer your own email app? Write to <a [href]="'mailto:' + email">{{ email }}</a
        >.
      </p>
      <p class="direct" i18n>
        Reporting a bug? You can also
        <a [href]="issuesUrl" target="_blank" rel="noopener">open an issue on GitHub</a>.
      </p>
    </main>
    <app-site-footer />
  `,
})
export class Contact {
  private readonly window = inject(DOCUMENT).defaultView;

  protected readonly email = CONTACT_EMAIL;
  protected readonly issuesUrl = ISSUES_URL;
  protected readonly topics = TOPICS;
  protected readonly drafted = signal(false);

  protected readonly contactForm = form(
    signal({ name: '', topic: TOPICS[0], message: '' }),
    (path) => {
      validate(path.name, ({ value }) =>
        value().trim() ? null : { kind: 'required', message: $localize`Enter your name.` },
      );
      validate(path.message, ({ value, valueOf }) => {
        if (!value().trim()) return { kind: 'required', message: $localize`Write a message.` };
        const url = mailtoUrl({
          name: valueOf(path.name),
          topic: valueOf(path.topic),
          message: value(),
        });
        return url.length > MAILTO_MAX
          ? {
              kind: 'too-long',
              message: $localize`That message is too long to send by email. Shorten it.`,
            }
          : null;
      });
    },
    { submission: { action: (f) => this.draft(f().value()) } },
  );

  /** The first error of a field once the user has left it or tried to submit. */
  protected errorOf(field: typeof this.contactForm.name): string | null {
    const state = field();
    return state.touched() ? (state.errors()[0]?.message ?? null) : null;
  }

  private async draft(value: {
    name: string;
    topic: string;
    message: string;
  }): Promise<TreeValidationResult> {
    this.window?.open(mailtoUrl(value), '_self');
    this.drafted.set(true);
    return null;
  }
}

function mailtoUrl(value: { name: string; topic: string; message: string }): string {
  const name = value.name.trim();
  const subject = encodeURIComponent(`${value.topic} (${name})`);
  const body = encodeURIComponent(`${value.message.trim()}\n\n${name}`);
  return `mailto:${CONTACT_EMAIL}?subject=${subject}&body=${body}`;
}
