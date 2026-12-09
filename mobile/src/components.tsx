import type { ReactNode } from 'react';
import { ActivityIndicator, Linking, Pressable, Text, TextInput, type TextInputProps } from 'react-native';
import { layout, usePalette } from './theme';

export function Field({ label, ...props }: TextInputProps & { label: string }) {
  const palette = usePalette();
  return (
    <>
      <Text style={{ color: palette.text, fontWeight: '600' }}>{label}</Text>
      <TextInput
        accessibilityLabel={label}
        placeholderTextColor={palette.muted}
        style={[layout.input, { borderColor: palette.border, color: palette.text, backgroundColor: palette.surface }]}
        {...props}
      />
    </>
  );
}

export function PrimaryButton({ title, busy, onPress, disabled }: { title: string; busy?: boolean; onPress: () => void; disabled?: boolean }) {
  const palette = usePalette();
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled: !!disabled || !!busy, busy: !!busy }}
      disabled={disabled || busy}
      onPress={onPress}
      style={({ pressed }) => [layout.button, { backgroundColor: palette.primary, opacity: disabled || busy ? 0.6 : pressed ? 0.85 : 1 }]}
    >
      {busy ? <ActivityIndicator color={palette.onPrimary} /> : <Text style={[layout.buttonText, { color: palette.onPrimary }]}>{title}</Text>}
    </Pressable>
  );
}

export function LinkButton({ title, onPress }: { title: string; onPress: () => void }) {
  const palette = usePalette();
  return (
    <Pressable accessibilityRole="button" onPress={onPress} style={layout.link}>
      <Text style={{ color: palette.primary, fontWeight: '600' }}>{title}</Text>
    </Pressable>
  );
}

export function ErrorText({ children }: { children: ReactNode }) {
  const palette = usePalette();
  return (
    <Text accessibilityRole="alert" style={{ color: palette.danger }}>
      {children}
    </Text>
  );
}

/**
 * The notice the license requires on every page of the user interface (see LICENSE,
 * "Attribution"). Never translated or changed; hidden only when the server has a branding removal
 * key (auth config `brandingRemoved`).
 */
export function CopyrightNotice({ hidden }: { hidden?: boolean }) {
  const palette = usePalette();
  if (hidden) return null;
  return (
    <Text style={{ color: palette.muted, fontSize: 11, textAlign: 'center', paddingVertical: 4 }}>
      Copyright 2026 KnockTwice by{' '}
      <Text accessibilityRole="link" style={{ color: palette.primary }} onPress={() => void Linking.openURL('https://audorix.com')}>
        audorix.com
      </Text>
    </Text>
  );
}
