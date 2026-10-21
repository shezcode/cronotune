import { TestBed } from '@angular/core/testing';
import { KeyValueStorage, SESSION_STORAGE } from './auth.service';
import { PLAYER_NAME_STORAGE_KEY, PlayerNameService } from './player-name.service';

function setup(storage: KeyValueStorage | null) {
  TestBed.configureTestingModule({ providers: [{ provide: SESSION_STORAGE, useValue: storage }] });
  return TestBed.inject(PlayerNameService);
}

describe('PlayerNameService', () => {
  it('restores a chosen name independently of the session and trims it before remembering it', () => {
    const values = new Map([[PLAYER_NAME_STORAGE_KEY, 'DJ Previous']]);
    const storage = {
      getItem: (key: string) => values.get(key) ?? null,
      setItem: (key: string, value: string) => values.set(key, value),
      removeItem: (key: string) => values.delete(key),
    };
    const names = setup(storage);
    expect(names.preferred()).toBe('DJ Previous');
    names.remember('  DJ Ñandú 🎵  ');
    TestBed.resetTestingModule();
    expect(setup(storage).preferred()).toBe('DJ Ñandú 🎵');
  });

  it('keeps a name in memory when browser storage throws', () => {
    const names = setup({
      getItem: () => {
        throw new Error('blocked');
      },
      setItem: () => {
        throw new Error('blocked');
      },
      removeItem: () => {},
    });
    names.remember('My name');
    expect(names.preferred()).toBe('My name');
  });

  it('ignores invalid stored and submitted names', () => {
    const setItem = vi.fn();
    const names = setup({ getItem: () => ' ', setItem, removeItem: vi.fn() });
    for (const name of ['', ' ', 'x', 'x'.repeat(33), 'DJ\nName']) names.remember(name);
    expect(names.preferred()).toBeNull();
    expect(setItem).not.toHaveBeenCalled();
  });
});
