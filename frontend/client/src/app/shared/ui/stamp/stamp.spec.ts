import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Stamp, StampVerdict } from './stamp';

@Component({ imports: [Stamp], template: `<app-stamp [verdict]="verdict()" />` })
class Host {
  verdict = signal<StampVerdict>('correct');
}

describe('Stamp', () => {
  function render(verdict: StampVerdict) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.verdict.set(verdict);
    fixture.detectChanges();
    return (fixture.nativeElement as HTMLElement).textContent!.trim();
  }

  it('spells out a correct placement', () => {
    expect(render('correct')).toBe('Correct!');
  });

  it('spells out a wrong placement', () => {
    expect(render('wrong')).toBe('Nope');
  });
});
