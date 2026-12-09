import { StyleSheet, useColorScheme } from 'react-native';

/** Knock Twice colours (the web app's teal), light and dark. */
export function usePalette() {
  const dark = useColorScheme() === 'dark';
  return dark
    ? { bg: '#0f1720', surface: '#17212b', text: '#e6edf3', muted: '#9aa4b4', border: '#2a3642', primary: '#3cc4b4', onPrimary: '#06211e', mine: '#134e48', danger: '#f87171' }
    : { bg: '#ffffff', surface: '#f4f6f8', text: '#1f2933', muted: '#5f6b7a', border: '#d9dee4', primary: '#0f766e', onPrimary: '#ffffff', mine: '#d7f2ee', danger: '#b91c1c' };
}

export type Palette = ReturnType<typeof usePalette>;

export const layout = StyleSheet.create({
  screen: { flex: 1 },
  form: { padding: 24, gap: 12 },
  title: { fontSize: 24, fontWeight: '700' },
  input: { borderWidth: 1, borderRadius: 8, paddingHorizontal: 12, paddingVertical: 10, fontSize: 16 },
  button: { borderRadius: 8, paddingVertical: 12, alignItems: 'center' },
  buttonText: { fontSize: 16, fontWeight: '600' },
  link: { paddingVertical: 8, alignItems: 'center' },
});
