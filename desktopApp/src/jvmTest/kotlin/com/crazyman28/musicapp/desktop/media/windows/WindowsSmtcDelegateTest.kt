package com.crazyman28.musicapp.desktop.media.windows

import kotlin.test.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class WindowsSmtcDelegateTest {
    private fun answers(iid: String) = ButtonPressedDelegate.answersQueryInterface(guid(iid))

    @Test
    fun `the ButtonPressed handler answers IUnknown, IAgileObject and its own delegate IID`() {
        assertTrue(answers("00000000-0000-0000-c000-000000000046"), "IUnknown")
        assertTrue(answers("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90"), "IAgileObject")
        assertTrue(answers("0557e996-7b23-5bae-aa81-ea0d671143a4"), "TypedEventHandler<SMTC, ButtonPressedEventArgs>")
    }

    @Test
    fun `every other interface gets E_NOINTERFACE instead of a vtable it does not have`() {
        assertFalse(answers("00000003-0000-0000-c000-000000000046"), "IMarshal")
        assertFalse(answers("00000038-0000-0000-c000-000000000046"), "IWeakReferenceSource")
        assertFalse(answers("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90"), "IInspectable")
        assertFalse(answers("00000018-0000-0000-c000-000000000046"), "IStdMarshalInfo")
        assertFalse(answers("ecc8691b-c1db-4dc0-855e-65f6c551af49"), "INoMarshal")
    }
}
