using System.Windows.Forms;

namespace VKiPT.Utilities
{
    internal static class FormHandle
    {
        /// <summary>
        /// Создать дескриптор окна в начале конструктора, до заполнения полей. Редактируемый выпадающий список (DropDown) при выборе
        /// совпавшего пункта делает отложенный вызов BeginInvoke; до создания окна это исключение «Невозможно вызвать BeginInvoke
        /// до создания дескриптора окна» — окно просто не открывалось.
        /// </summary>
        public static void Ensure(Form f)
        {
            try { if (!f.IsHandleCreated) { var h = f.Handle; } } catch { }
        }
    }
}
