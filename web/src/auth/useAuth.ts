import { useSyncExternalStore } from 'react';
import { getSessionSnapshot, subscribeSession } from './session';

// Oturum deposunu (bellek + sessionStorage) React'e bağlar.
export const useAuth = () =>
  useSyncExternalStore(subscribeSession, getSessionSnapshot);
