namespace MetaChatbot.Services
{
    using System.Collections.Generic;

    public class NamePicker
    {
        private static Random random = new Random();

        public static string ChooseRandomName(List<string> names)
        {
            if (names == null || names.Count == 0)
                return null; // or throw an exception

            int index = random.Next(names.Count);
            return names[index];
        }
    }
}
