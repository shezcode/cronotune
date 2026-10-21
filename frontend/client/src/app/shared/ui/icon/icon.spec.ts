import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Icon } from './icon';

@Component({ imports: [Icon], template: `<app-icon name="crown" [label]="label()" />` })
class Host {
  label = signal<string | undefined>(undefined);
}

describe('Icon', () => {
  function render(label?: string) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.label.set(label);
    fixture.detectChanges();
    return (fixture.nativeElement as HTMLElement).querySelector('svg')!;
  }

  it('is hidden from assistive technology when it is decorative', () => {
    const svg = render();

    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.getAttribute('role')).toBeNull();
  });

  it('is announced as an image with its label when it carries meaning', () => {
    const svg = render('Host');

    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe('Host');
    expect(svg.getAttribute('aria-hidden')).toBeNull();
  });
});
