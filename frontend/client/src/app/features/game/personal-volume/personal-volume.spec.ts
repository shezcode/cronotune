import { TestBed } from '@angular/core/testing';
import { AudioOutput } from '../../../core/audio/audio-output.service';
import { PersonalVolume } from './personal-volume';

describe('PersonalVolume', () => {
  afterEach(() => {
    localStorage.clear();
    vi.restoreAllMocks();
  });
  it('labels its range with a percentage and updates output immediately without a preview', async () => {
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue();
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});
    localStorage.clear();
    const fixture = TestBed.createComponent(PersonalVolume);
    const output = TestBed.inject(AudioOutput);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const slider = el.querySelector('input')!;
    expect(slider.labels?.[0].textContent).toContain('Personal volume');
    expect(slider.getAttribute('aria-valuetext')).toBe('50%');
    expect(slider.min).toBe('0');
    expect(slider.max).toBe('100');
    slider.value = '29';
    slider.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(output.volume()).toBe(29);
    expect(slider.getAttribute('aria-valuetext')).toBe('29%');
    el.querySelector('button')!.click();
    expect(output.muted()).toBe(true);
  });

  it('reads 0% while muted and offers to unmute, then restores the kept level', async () => {
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue();
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});
    const fixture = TestBed.createComponent(PersonalVolume);
    const output = TestBed.inject(AudioOutput);
    output.setVolume(32);
    output.toggleMute();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const slider = el.querySelector('input')!;
    const button = el.querySelector('button')!;
    expect(slider.value).toBe('0');
    expect(slider.getAttribute('aria-valuetext')).toBe('0%');
    expect(button.getAttribute('aria-label')).toBe('Unmute audio');
    expect(button.classList).toContain('muted');

    button.click();
    await fixture.whenStable();
    expect(slider.value).toBe('32');
    expect(button.getAttribute('aria-label')).toBe('Mute audio');
  });

  it('joins the panel above it when attached', async () => {
    const fixture = TestBed.createComponent(PersonalVolume);
    const el = fixture.nativeElement as HTMLElement;
    await fixture.whenStable();
    expect(el.classList).not.toContain('attached');

    fixture.componentRef.setInput('attached', true);
    await fixture.whenStable();
    expect(el.classList).toContain('attached');
  });
});
