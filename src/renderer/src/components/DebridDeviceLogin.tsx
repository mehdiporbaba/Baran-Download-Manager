import { useEffect, useState } from 'react'
import { useApp } from '../state'

type DeviceState = { state: 'idle' | 'waiting' | 'connected' | 'expired'; userCode?: string; verificationUrl?: string; expiresAt?: number; nextPollAt?: number }
export function DebridDeviceLogin({ onConnected, refreshKey }: { onConnected?: () => Promise<void>; refreshKey?: unknown }): React.JSX.Element | null {
  const { settings, pushToast } = useApp()
  const fa = settings.language === 'fa', api = window.pulse.connected
  const [state, setState] = useState<DeviceState>({ state: 'idle' }), [busy, setBusy] = useState(false)
  useEffect(() => { if (api) void api('debridOAuth', { action: 'status' }).then(value => setState(value as DeviceState)).catch(error => pushToast('error', error.message)) }, [refreshKey])
  if (!api) return null
  async function perform(action: string): Promise<void> {
    setBusy(true)
    try {
      const value = await api!('debridOAuth', { action }) as DeviceState
      setState(value)
      if (value.state === 'connected') { await onConnected?.(); if (action === 'poll') pushToast('success', fa ? 'حساب متصل شد.' : 'Account connected.') }
    } catch (error) { pushToast('error', (error as Error).message) } finally { setBusy(false) }
  }
  return <div className="space-y-2 rounded-lg border border-line p-3">
    <h4 className="font-medium">{fa ? 'ورود Real-Debrid با کد' : 'Real-Debrid device sign-in'}</h4>
    <p className="text-xs text-muted">{fa ? 'اجازه دسترسی را در سایت رسمی صادر می‌کنی. رمز حساب در باران وارد نمی‌شود؛ مجوز و توکن تمدید برای کاربر ویندوز رمزگذاری می‌شوند.' : 'Approve access on the official website. Baran never asks for your account password; authorization and refresh credentials are encrypted for your Windows user.'}</p>
    {state.state === 'waiting' ? <>
      <p>{fa ? 'این کد را در سایت رسمی وارد کن:' : 'Enter this code on the official website:'} <strong dir="ltr" className="select-all font-mono">{state.userCode}</strong></p>
      <button className="btn btn-ghost" onClick={() => { if (state.verificationUrl) void window.pulse.openExternal(state.verificationUrl) }}>{fa ? 'بازکردن سایت رسمی' : 'Open official website'}</button>
      <button className="btn btn-primary" disabled={busy} onClick={() => void perform('poll')}>{fa ? 'بررسی پس از تأیید' : 'Check after approval'}</button>
      <button className="btn btn-ghost" disabled={busy} onClick={() => void perform('cancel')}>{fa ? 'لغو ورود' : 'Cancel sign-in'}</button>
    </> : <>
      {state.state === 'connected' && <p role="status">{fa ? 'ورود با کد فعال است. تمدید توکن هنگام استفاده انجام می‌شود.' : 'Device sign-in is connected. Tokens refresh when used.'}</p>}
      {state.state === 'expired' && <p role="status">{fa ? 'کد منقضی شد؛ یک کد جدید بگیر.' : 'The code expired. Request a new one.'}</p>}
      <button className="btn btn-ghost" disabled={busy} onClick={() => void perform('begin')}>{fa ? 'دریافت کد ورود' : 'Get sign-in code'}</button>
    </>}
  </div>
}
