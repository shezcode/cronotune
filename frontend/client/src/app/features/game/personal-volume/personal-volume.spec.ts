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
});
