import { ComponentRef, Injector, Service, inject } from '@angular/core';
import { createGlobalPositionStrategy, createOverlayRef } from '@angular/cdk/overlay';
import { ComponentPortal } from '@angular/cdk/portal';
import { ToastKind } from './toast';
import { ToastItem, ToastStack } from './toast-stack';

const DEFAULT_DURATION_MS = 5000;

export interface ToastOptions {
  /** Defaults to a notice. */
  kind?: ToastKind;
  /** How long it stays up; `null` keeps it until it is dismissed. Defaults to 5 seconds. */
  durationMs?: number | null;
}

export interface ToastRef {
  dismiss(): void;
}

/** Shows toasts for errors and connection notices in a CDK overlay pinned to the bottom of the screen. */
@Service()
export class ToastService {
  private readonly injector = inject(Injector);
  private stack: ComponentRef<ToastStack> | null = null;
  private items: readonly ToastItem[] = [];
  private nextId = 0;

  show(message: string, { kind = 'notice', durationMs = DEFAULT_DURATION_MS }: ToastOptions = {}): ToastRef {
    const id = this.nextId++;
    this.render([...this.items, { id, message, kind }]);
    const timer = durationMs === null ? undefined : setTimeout(() => this.dismiss(id), durationMs);
    return {
      dismiss: () => {
        clearTimeout(timer);
        this.dismiss(id);
      },
    };
  }

  private dismiss(id: number): void {
    this.render(this.items.filter((t) => t.id !== id));
  }

  private render(items: readonly ToastItem[]): void {
    this.items = items;
    this.stack ??= this.attachStack();
    this.stack.setInput('toasts', items);
  }

  private attachStack(): ComponentRef<ToastStack> {
    const overlay = createOverlayRef(this.injector, {
      positionStrategy: createGlobalPositionStrategy(this.injector).centerHorizontally().bottom('1rem'),
    });
    const stack = overlay.attach(new ComponentPortal(ToastStack));
    stack.instance.dismissed.subscribe((id) => this.dismiss(id));
    return stack;
  }
}
