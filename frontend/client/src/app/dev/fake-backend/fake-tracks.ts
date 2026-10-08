import { Card } from '../../core/api/contract';

/** Dev-only fixed track list. Never ships in a production bundle (see environments/dev-backend.ts). */
export const FAKE_TRACKS: readonly Card[] = [
  { title: 'Billie Jean', artist: 'Michael Jackson', releaseYear: 1983 },
  { title: 'Smells Like Teen Spirit', artist: 'Nirvana', releaseYear: 1991 },
  { title: 'Bohemian Rhapsody', artist: 'Queen', releaseYear: 1975 },
  { title: 'Wonderwall', artist: 'Oasis', releaseYear: 1995 },
  { title: 'Hey Ya!', artist: 'OutKast', releaseYear: 2003 },
  { title: 'Rolling in the Deep', artist: 'Adele', releaseYear: 2010 },
  { title: 'Like a Prayer', artist: 'Madonna', releaseYear: 1989 },
  { title: 'Hotel California', artist: 'Eagles', releaseYear: 1977 },
  { title: 'Get Lucky', artist: 'Daft Punk', releaseYear: 2013 },
  { title: 'Take On Me', artist: 'a-ha', releaseYear: 1985 },
  { title: 'Crazy in Love', artist: 'Beyoncé', releaseYear: 2003 },
  { title: 'Back in Black', artist: 'AC/DC', releaseYear: 1980 },
  { title: 'Uptown Funk', artist: 'Mark Ronson', releaseYear: 2014 },
  { title: 'Lose Yourself', artist: 'Eminem', releaseYear: 2002 },
  { title: 'Dancing Queen', artist: 'ABBA', releaseYear: 1976 },
];
