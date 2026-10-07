import { Provider } from '@angular/core';
import { HttpInterceptorFn } from '@angular/common/http';
import { fakeHttpInterceptor, provideFakeBackend } from '../app/dev/fake-backend/provide-fake-backend';

export const devInterceptors: HttpInterceptorFn[] = [fakeHttpInterceptor];
export const devProviders: Provider[] = provideFakeBackend();
