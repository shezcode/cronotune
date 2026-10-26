import { DOCUMENT } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Contact } from './contact';

async function setup() {
  TestBed.configureTestingModule({ imports: [Contact], providers: [provideRouter([])] });
  const open = vi.spyOn(TestBed.inject(DOCUMENT).defaultView!, 'open').mockReturnValue(null);
  const fixture = TestBed.createComponent(Contact);
  await fixture.whenStable();
  const el = fixture.nativeElement as HTMLElement;

  const q = <T extends HTMLElement>(testId: string) =>
    el.querySelector<T>(`[data-testid="${testId}"]`)!;
  const type = async (testId: string, value: string) => {
    const field = q<HTMLInputElement>(testId);
    field.value = value;
    field.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  const submit = async () => {
    q<HTMLButtonElement>('contact-submit').click();
    await fixture.whenStable();
  };
  return { el, open, q, type, submit };
}

describe('Contact', () => {
  // window.open is a shared global, so a spy would carry its calls into the next test.
  afterEach(() => vi.restoreAllMocks());

  it('wraps a main with a single h1 in the site header and footer', async () => {
    const { el } = await setup();
    expect(el.querySelector('app-site-header')).not.toBeNull();
    expect(el.querySelector('app-site-footer')).not.toBeNull();
    expect(el.querySelectorAll('main h1')).toHaveLength(1);
    expect(el.querySelector('main h1')?.textContent).toBe('Contact');
  });

  it('links to the GitHub issues for bug reports', async () => {
    const { el } = await setup();
    expect(
      el.querySelector('a[href="https://github.com/shezcode/cronotune/issues"]'),
    ).not.toBeNull();
  });

  it('flags empty fields on submit and opens no email', async () => {
    const { el, open, submit } = await setup();
    await submit();
    expect([...el.querySelectorAll('[role="alert"]')].map((a) => a.textContent?.trim())).toEqual([
      '✕ Enter your name.',
      '✕ Write a message.',
    ]);
    expect(open).not.toHaveBeenCalled();
  });

  it('drafts an email to contact@cronotune.com with the topic, name and message', async () => {
    const { el, open, q, type, submit } = await setup();
    await type('contact-name', 'Ann');
    await type('contact-topic', 'Feedback');
    await type('contact-message', 'Love the game & the decks!');
    await submit();

    const url = new URL(open.mock.calls[0][0] as string);
    expect(url.protocol).toBe('mailto:');
    expect(url.pathname).toBe('contact@cronotune.com');
    expect(url.searchParams.get('subject')).toBe('Feedback (Ann)');
    expect(url.searchParams.get('body')).toBe('Love the game & the decks!\n\nAnn');
    expect(open.mock.calls[0][1]).toBe('_self');
    expect(q('contact-status').textContent).toContain('Your email app should open');
    expect(el.querySelectorAll('[role="alert"]')).toHaveLength(0);
  });

  it('always shows the address as a mailto link', async () => {
    const { el } = await setup();
    expect(el.querySelector('a[href="mailto:contact@cronotune.com"]')).not.toBeNull();
  });

  it('rejects a blank name and a message too long for a mailto link', async () => {
    const { el, open, type, submit } = await setup();
    await type('contact-name', '   ');
    await type('contact-message', 'é'.repeat(400));
    await submit();
    expect([...el.querySelectorAll('[role="alert"]')].map((a) => a.textContent?.trim())).toEqual([
      '✕ Enter your name.',
      '✕ That message is too long to send by email. Shorten it.',
    ]);
    expect(open).not.toHaveBeenCalled();
  });
});
