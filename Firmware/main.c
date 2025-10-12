//
// Copyright (c) 2025 Charles Donohue
// This code is licensed under MIT license (see LICENSE file for details)
//

#include "mcc_generated_files/system/system.h"

#include "usb_cdc.h"
#include "usb_cdc_virtual_serial_port.h"

#include <util/delay.h>

#define CDC_USES_INTERRUPTS 1

#define SERVO_PERIOD_MS 50
#define SERVO_COMMAND_DURATION_MS 1200

void SystickCallback(void);
void handleRecv(uint8_t data);

void SetLED1(uint16_t v) { TCA0_Compare0BufferSet(v); }
void SetLED2(uint16_t v) { TCA0_Compare1BufferSet(v); }
void SetLED3(uint16_t v) { TCA0_Compare2BufferSet(v); }
void EnableLeds(bool b) { if (b) LEDS_OE_SetHigh(); else LEDS_OE_SetLow(); }

void SetServoPos(uint16_t v);

/*
    Main application
*/

int main(void)
{
    SYSTEM_Initialize();

    EnableLeds(true);
    
    // cycle lights
    SetLED1(0x00FF);    
    _delay_ms(100);
    SetLED1(0x0000);
    SetLED2(0x00FF);    
    _delay_ms(100);
    SetLED2(0x0000);
    SetLED3(0x00FF);    
    _delay_ms(100);
    SetLED3(0x0000);
    
    SetLED3(0x00A0);
    
    RTC_SetPITIsrCallback(SystickCallback);
    
    USB_Start();
  

    // Main loop is the virtual serial handler
    while(1)
    {
#if !CDC_USES_INTERRUPTS
        USBDevice_Handle();  
#endif
        if (USB_CDCDataTerminalReady())
        {
            if (!USB_CDCTxBusy())
            {
                uint8_t cdcData;
                uint8_t cdcStatus;
                cdcStatus = USB_CDCRead(&cdcData);
                if (cdcStatus == CDC_SUCCESS)
                {
                    handleRecv(cdcData);
                }
            }
            USB_CDCVirtualSerialPortHandler();
        }
    }
}

#define COMMAND_PACKET_MAGIC 0x4D

typedef struct s_command_packet
{
    uint8_t magic;
    uint8_t flags;
    uint16_t led1;
    uint16_t led2;
    uint16_t led3;
    uint16_t servo;
} command_packet;

void HandlePacketReceived(command_packet* pkt)
{
    if (pkt->magic == COMMAND_PACKET_MAGIC)
    {
        SetLED1(pkt->led1);
        SetLED2(pkt->led2);
        SetLED3(pkt->led3);
        
        SetServoPos(pkt->servo);
    }
    else
    {
        //SetLED1(0xFFFF);
        IO_PA5_Toggle();
    }
}

static command_packet s_recv_packet;
volatile uint8_t s_cursor_index;
volatile uint8_t s_cursor_timer;
inline void UpdateRecvTimer()
{
    if (s_cursor_index == 0) return;
    
    if (s_cursor_timer > 0)
    {
        --s_cursor_timer;
    }
    else
    {
        // timeout
        SetLED1(0x00FF);
        s_cursor_index = 0;
        s_cursor_timer = 0;
    }
}

void handleRecv(uint8_t data)
{
    cli();
    if (s_cursor_index == 0) { s_cursor_timer = 50; } // timeout for packet
    sei();
    
    *(((uint8_t*)&s_recv_packet) + s_cursor_index) = data;
    ++s_cursor_index;
    
    if (s_cursor_index >= sizeof(command_packet))
    {
        s_cursor_index = 0;
        HandlePacketReceived(&s_recv_packet);
    }
}

uint8_t servo_period_counter;
uint16_t servo_command_counter;
uint16_t servo_set;
void SetServoPos(uint16_t v)
{
    cli();
    servo_set = v;
    servo_command_counter = SERVO_COMMAND_DURATION_MS;
    sei();
}

void SystickCallback(void)
{
    UpdateRecvTimer();
    
    if(servo_command_counter) { --servo_command_counter; }
    
    // Start one-shot pulse every 100 ms
    if (++servo_period_counter >= SERVO_PERIOD_MS)
    {
        servo_period_counter = 0;
    
        if (servo_command_counter)
        {
            // Trigger one-shot timer
            TCB1_PeriodSet(servo_set);
            TCB1_CounterSet(0);
            TCB1_Start();            
        }
    }
}