import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from './app.routes';

describe('Public page routes', () => {
  it('keeps FAQ navigation at /faq from both public pages', async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient()],
    });
    const harness = await RouterTestingHarness.create();
    const router = TestBed.inject(Router);

    for (const url of ['/rules', '/faq']) {
      await harness.navigateByUrl(url);
      const faqLink =
        harness.routeNativeElement?.querySelector<HTMLAnchorElement>('a[href="/faq"]');
      expect(faqLink).not.toBeNull();
      faqLink!.click();
      await harness.fixture.whenStable();
      expect(router.url).toBe('/faq');
      expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe(
        'Frequently asked questions',
      );
    }
  });
});
